"""Import checked, locally staged public Telegram previews. No network or archives.

python scripts/import_public_previews.py --batch reviewed_batch.json --dry-run
python scripts/import_public_previews.py --batch reviewed_batch.json

Public usernames are source identities, never invented numeric Telegram ids.
Original photos/manifests stay in source_media/public, outside the deployed dist.
"""
from __future__ import annotations

import argparse
import copy
import hashlib
import json
import re
import shutil
import sys
from collections import Counter, defaultdict
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlparse

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))
import import_exports as base


def checked_post(url, expected_username=None, expected_message=None):
    parsed = urlparse(url)
    parts = parsed.path.strip('/').split('/')
    if parsed.scheme != 'https' or parsed.netloc.lower() not in {'t.me', 'www.t.me'} or len(parts) != 2 or not re.fullmatch(r'[A-Za-z0-9_]{4,64}', parts[0]) or not parts[1].isdigit():
        raise ValueError(f'Not an original Telegram message URL: {url}')
    if expected_username and parts[0].casefold() != expected_username.casefold():
        raise ValueError('Source channel and original message URL disagree')
    if expected_message is not None and int(parts[1]) != int(expected_message):
        raise ValueError('Source message id and original URL disagree')
    return parts[0].casefold(), int(parts[1])


def visual_hash(path):
    with Image.open(path) as image:
        width, height = image.size
        pixels = list(image.convert('L').resize((9, 8)).getdata())
    value = 0
    for row in range(8):
        for col in range(8):
            value = (value << 1) | (pixels[row * 9 + col] > pixels[row * 9 + col + 1])
    return value, width / height


def source_key(source):
    try:
        return checked_post(source.get('source') or source.get('previewLink') or '')
    except ValueError:
        return None


def load_batch(path, image_root):
    data = base.read_json(path)
    rows = []
    for item in data.get('items', []):
        row = copy.deepcopy(item)
        if row.get('sourcePageChecked') is not True:
            raise ValueError('Public source page must be checked before import')
        username = row['channelUsername']
        key = checked_post(row['telegramSourceLink'], username, row['messageId'])
        image_path = Path(row['imagePath'])
        image_path = (path.parent / image_path).resolve() if not image_path.is_absolute() else image_path.resolve()
        image_path.relative_to(image_root)
        image_bytes = image_path.read_bytes()
        digest = hashlib.sha256(image_bytes).hexdigest()
        if row.get('imageSha256') and row['imageSha256'] != digest:
            raise ValueError('Downloaded preview hash does not match staged manifest')
        with Image.open(image_path) as image:
            fmt = image.format
            image.verify()
        if fmt not in {'JPEG', 'PNG', 'WEBP'}:
            raise ValueError('Only actual JPEG/PNG/WebP preview images are accepted')
        review = row.get('visualReview') or {}
        if review.get('assetType') not in base.ASSET_TYPES or not review.get('reviewed'):
            raise ValueError('This reviewed batch needs explicit actual-image review evidence')
        archives = row.get('archiveLinks', [])
        for archive in archives:
            checked_post(archive['source'], username, archive['messageId'])
            if not archive.get('filename') or not archive.get('associationEvidence'):
                raise ValueError('Attachment links need a real filename and association evidence')
        if review['assetType'] == 'revit' and not any(re.search(r'\.(rfa|rvt)\b', a['filename'], re.I) for a in archives):
            raise ValueError('Revit kind requires actual .rfa/.rvt filename evidence')
        claims = base.model_ids(row.get('caption', '') + ' ' + ' '.join(a['filename'] for a in archives))
        if not set(row.get('modelIds', [])).issubset(set(claims)):
            raise ValueError('Model ids need exact caption/attachment-filename evidence')
        row.update(_key=key, _image_path=image_path, _sha=digest, _extension={'JPEG': 'jpg', 'PNG': 'png', 'WEBP': 'webp'}[fmt], _claims=claims)
        rows.append(row)
    if not rows or len({r['_key'] for r in rows}) != len(rows):
        raise ValueError('Batch must contain distinct checked source posts')
    return data, rows


def run(args):
    batch_path = Path(args.batch).resolve()
    image_root = Path(args.image_root).resolve() if args.image_root else batch_path.parent
    batch, incoming = load_batch(batch_path, image_root)
    catalog_path = Path(args.catalog).resolve()
    output = Path(args.output_dir).resolve()
    old = base.read_json(catalog_path)
    models = copy.deepcopy(old['models'])
    coverage_path = Path(args.coverage).resolve()
    coverage = base.read_json(coverage_path)
    original_count = len(models)
    by_source, by_sha, by_id = {}, defaultdict(list), defaultdict(list)
    visual = []
    for model in models:
        for source in model.get('sources', []):
            key = source_key(source)
            if key:
                by_source[key] = model
        for digest in model.get('imageHashes', []):
            by_sha[digest].append(model)
        for ident in model.get('modelIds', []):
            by_id[ident].append(model)
    # Perceptual resemblance only creates candidates, never automatic merges.
    if not args.skip_visual_hash:
        for model in models:
            image_path = catalog_path.parent / model['image']
            if image_path.is_file():
                digest, aspect = visual_hash(image_path)
                visual.append((digest, aspect, model['id']))
    added = updated = merged = 0
    originals, manifests, hashes = [], defaultdict(list), []
    review_overrides_path = Path(args.overrides).resolve()
    overrides_data = base.read_json(review_overrides_path)
    for row in incoming:
        key, username = row['_key'], row['channelUsername']
        kind = row['visualReview']['assetType']
        model = by_source.get(key)
        decision = 'existing_source_updated' if model else 'new_record'
        if model is None:
            for candidate in by_sha.get(row['_sha'], []):
                candidate_claims = set(candidate.get('modelIds', []))
                if candidate.get('assetType') == kind and (not candidate_claims or not row['_claims'] or candidate_claims & set(row['_claims'])):
                    model = candidate
                    decision = 'identical_preview_merged'
                    merged += 1
                    break
        visual_digest, aspect = visual_hash(row['_image_path'])
        neighbors = sorted(((visual_digest ^ digest).bit_count(), ident) for digest, ratio, ident in visual if abs(ratio - aspect) < .025 and (visual_digest ^ digest).bit_count() <= 3)[:3]
        id_candidates = sorted({m['id'] for ident in row['_claims'] for m in by_id.get(ident, [])})
        if model is None:
            ident = f'web-{key[0]}-{key[1]}'
            model = {'id': ident, 'ref': f'WEB-{username}-{key[1]}', 'name': row.get('title') or f'Preview {username}/{key[1]}', 'category': row['visualReview']['category'], 'image': '', 'source': row['telegramSourceLink'], 'channel': row.get('channelName') or username, 'archives': '', 'caption': row.get('caption', ''), 'tags': [], 'date': row.get('date', ''), 'renderer': 'Not specified', 'sources': [], 'modelIds': [], 'sourceModelIds': [], 'sourceModelIdsVerified': False, 'imageHashes': [], 'nameStatus': 'caption_derived_unverified' if row.get('title') else 'missing', 'modelIdStatus': 'missing'}
            models.append(model)
            added += 1
        else:
            updated += 1
        previous_source = next((s for s in model.get('sources', []) if source_key(s) == key), None)
        source_changed = bool(previous_source and previous_source.get('imageSha256') != row['_sha'])
        revision_pending = bool(model.get('publicRevisionReviewRequired'))
        fresh_image_review = row['visualReview'].get('reviewedImageSha256') == row['_sha']
        if source_changed:
            model.setdefault('sourceRevisionHistory', []).append(copy.deepcopy(previous_source))
            model.setdefault('reviewHistory', []).append({'imageSha256': previous_source.get('imageSha256'), 'source': previous_source.get('source'), 'visualReview': copy.deepcopy(model.get('visualReview', {}))})
        preview = f"images/web-{row['_sha']}.webp"
        original_relative = Path('source_media') / 'public' / username / f"{key[1]}-{row['_sha'][:16]}.{row['_extension']}"
        if not args.dry_run:
            destination = ROOT / original_relative
            destination.parent.mkdir(parents=True, exist_ok=True)
            if not destination.exists():
                shutil.copy2(row['_image_path'], destination)
            if hashlib.sha256(destination.read_bytes()).hexdigest() != row['_sha']:
                raise ValueError('Retained original photo failed byte verification')
            base.write_preview(row['_image_path'], output / preview)
        source = {'channelId': 'public:' + username, 'channelIdentityType': 'public_username', 'telegramChannelId': None, 'channel': row.get('channelName') or username, 'messageId': key[1], 'source': row['telegramSourceLink'], 'previewLink': row['telegramSourceLink'], 'archiveLinks': copy.deepcopy(row.get('archiveLinks', [])), 'caption': row.get('caption', ''), 'date': row.get('date', ''), 'image': preview, 'imageSha256': row['_sha'], 'originalImageFilename': row['_image_path'].name, 'retainedOriginalPath': original_relative.as_posix(), 'imageUrl': row['imageUrl'], 'sourcePage': row['sourcePage'], 'checkedAt': row.get('checkedAt') or batch.get('checkedAt'), 'imageStatus': 'retained', 'linkStatus': 'public_preview_checked', 'modelIdStatus': 'provided' if row['_claims'] else 'missing', 'nameStatus': model['nameStatus'], 'downloadStatus': 'Archive linked' if row.get('archiveLinks') else 'Archive not verified'}
        model['sources'] = [s for s in model['sources'] if source_key(s) != key] + [source]
        if decision != 'identical_preview_merged':
            model.update(image=preview, caption=row.get('caption', ''), source=row['telegramSourceLink'], name=row.get('title') or model['name'], date=row.get('date', model.get('date', '')))
        for ident in row['_claims']:
            base.unique_append(model['modelIds'], ident)
        base.unique_append(model['imageHashes'], row['_sha'])
        model['modelIdStatus'] = 'conflicted' if model.get('identityConflict') else 'provided' if model['modelIds'] else 'missing'
        model['archives'] = ' | '.join(dict.fromkeys(a['filename'] for s in model['sources'] for a in s.get('archiveLinks', [])))
        model['downloadStatus'] = 'Archive linked' if model['archives'] else 'Archive not verified'
        model['duplicateCheck'] = {'decision': decision, 'explicitIdCandidates': id_candidates, 'visualHashCandidates': [{'id': ident, 'distance': distance, 'status': 'Resemblance only; not merged automatically'} for distance, ident in neighbors if ident != model['id']]}
        review = dict(row['visualReview'], decision='include', reviewBasis='Actual public-preview photo visually reviewed; public source page and CDN image checked')
        review['reviewedImageSha256'] = row['_sha']
        if not model.get('visualReview') or decision != 'identical_preview_merged':
            base.apply_review(model, review)
            overrides_data['models'][model['id']] = review
        if revision_pending and fresh_image_review and not model.get('identityConflictGroup'):
            model['publicRevisionReviewRequired'] = False
            model['identityConflict'] = False
            model.pop('identityConflictReason', None)
        base.enrich_classification(model)
        if (source_changed or revision_pending) and not fresh_image_review:
            model.update(publicRevisionReviewRequired=True, identityConflict=True, identityConflictReason='Public post preview changed; a new image-specific review is required', assetType='unknown', type='Unclassified', category='Other', taxonomy={'category': 'Other', 'subcategory': None}, reviewStatus='needs_review', classificationConfidence='low', previewScope='unknown')
            model['visualReview'] = {'reviewed': False, 'reason': 'Previous review belongs to the archived preview revision'}
            model['classificationEvidence'] = [{'kind': 'source_revision', 'text': 'The checked source URL now displays different image bytes; previous visual review was archived, not reused'}]
            overrides_data['models'][model['id']] = {'decision': 'include', 'reviewed': False, 'assetType': 'unknown', 'type': 'Unclassified', 'category': 'Other', 'reason': 'Public source revision requires new image-specific approval'}
        by_source[key] = model
        by_sha[row['_sha']].append(model)
        for ident in row['_claims']:
            by_id[ident].append(model)
        retained = {k: v for k, v in row.items() if not k.startswith('_')}
        retained.update(retainedOriginalPath=original_relative.as_posix(), imageSha256=row['_sha'], catalogueId=model['id'], importDecision=decision, visualReview=copy.deepcopy(model.get('visualReview', {})))
        manifests[username].append(retained)
        originals.append(original_relative.as_posix())
        hashes.append({'id': model['id'], 'idCandidates': id_candidates, 'visualCandidates': neighbors})
    channel_rows = coverage.get('channels', [])
    for username, rows in manifests.items():
        source_key_name = 'public:' + username
        existing = next((c for c in channel_rows if str(c.get('username', '')).casefold() == username.casefold() or c.get('sourceKey', '').casefold() == source_key_name.casefold()), None)
        if existing is None:
            existing = {'id': None, 'name': rows[0].get('channelName') or username, 'username': username, 'sourceKey': source_key_name, 'identityType': 'public_username', 'telegramChannelId': None}
            channel_rows.append(existing)
        if existing.get('fullHistory') and existing.get('snapshotSha256'):
            existing.setdefault('desktopSnapshot', {k: existing[k] for k in ('status', 'fullHistory', 'importedAt', 'snapshotSha256', 'exportMessageCount', 'note') if k in existing})
        existing.update(status='Partial public snapshot', fullHistory=False, partialSnapshot=True, sourcePreviewChecked=True, sourceLinksVerified=False, checkedAt=batch.get('checkedAt'), observedPreviewPosts=len(rows), indexedPublicPosts=len({s['messageId'] for m in models for s in m.get('sources', []) if s.get('channelIdentityType') == 'public_username' and s.get('channelId', '').casefold() == source_key_name.casefold()}), note='Checked public preview posts only. Not a channel-history export, archive download, or entitlement verification.')
    report = {'batchPosts': len(incoming), 'added': added, 'updatedSources': updated, 'identicalPreviewMerges': merged, 'before': original_count, 'after': len(models), 'retainedOriginals': len(originals), 'sourceChannels': list(manifests), 'visualCandidates': sum(bool(h['visualCandidates']) for h in hashes), 'idCandidates': sum(bool(h['idCandidates']) for h in hashes), 'dryRun': args.dry_run}
    if not args.dry_run:
        result = dict(old, models=models, publicPreviewUpdatedAt=batch.get('checkedAt'))
        shared_manifest = output / 'shared-library' / 'manifest.json'
        total_records = len(models)
        if shared_manifest.is_file():
            shared = base.read_json(shared_manifest)
            total_records += shared['importedRecords']
            shared['totalCatalogueRecords'] = total_records
            shared_manifest.write_text(json.dumps(shared, ensure_ascii=False, separators=(',', ':')), 'utf-8')
        coverage.update(channels=channel_rows, recordCount=total_records, uniqueModels=len(models), updatedAt=batch.get('checkedAt'), publicPreviewUpdatedAt=batch.get('checkedAt'), classificationSummary={'assetTypes': dict(Counter(m.get('assetType', 'unknown') for m in models)), 'reviewStatus': dict(Counter(m.get('reviewStatus', 'needs_review') for m in models))})
        output.mkdir(parents=True, exist_ok=True)
        (output / 'catalog.json').write_text(json.dumps(result, ensure_ascii=False, separators=(',', ':')), 'utf-8')
        (output / 'channels.json').write_text(json.dumps(coverage, ensure_ascii=False, indent=2), 'utf-8')
        review_overrides_path.write_text(json.dumps(overrides_data, ensure_ascii=False, indent=2), 'utf-8')
        for username, rows in manifests.items():
            manifest_path = ROOT / 'source_media' / 'public' / username / 'manifest.json'
            prior = base.read_json(manifest_path).get('items', []) if manifest_path.exists() else []
            merged_rows = {(r['channelUsername'].casefold(), r['messageId']): r for r in prior}
            for row in rows:
                merged_rows[(row['channelUsername'].casefold(), row['messageId'])] = row
            manifest_path.write_text(json.dumps({'scope': 'Partial checked public previews; original photos retained, no archives downloaded', 'checkedAt': batch.get('checkedAt'), 'items': list(merged_rows.values())}, ensure_ascii=False, indent=2), 'utf-8')
    if args.report:
        Path(args.report).write_text(json.dumps(report, indent=2), 'utf-8')
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--batch', required=True)
    parser.add_argument('--catalog', default=str(ROOT / 'dist' / 'catalog.json'))
    parser.add_argument('--coverage', default=str(ROOT / 'dist' / 'channels.json'))
    parser.add_argument('--overrides', default=str(ROOT / 'reviewed_overrides.json'))
    parser.add_argument('--output-dir', default=str(ROOT / 'dist'))
    parser.add_argument('--image-root')
    parser.add_argument('--dry-run', action='store_true')
    parser.add_argument('--skip-visual-hash', action='store_true', help='Explicitly skip optional perceptual candidate scan; exact-byte and source/id checks still run')
    parser.add_argument('--report')
    print(json.dumps(run(parser.parse_args()), ensure_ascii=True))


if __name__ == '__main__':
    main()
