"""Build the website's visual-similarity index (dist/visual/) for "find similar" image search.

Every record with a preview gets a CLIP ViT-B/32 image embedding. The model is the same int8 ONNX file the browser
loads from dist/vendor/models/clip-vit-base-patch32/. The embeddings are reduced with PCA, L2-normalised and stored
as int8 shards. The browser embeds an uploaded image or a moodboard crop with the same model and the same projection,
then ranks records by dot product.

Incremental by default: the PCA projection and the existing shard order are kept, and only new records are embedded
and appended. Records withdrawn from the catalogue stay in the shards, and the website skips ids it no longer knows.
Pass --rebuild to refit PCA and rewrite every shard.

  node scripts/list_visual_images.cjs > %USERPROFILE%/NarrativeVisual/visual-list.jsonl
  python scripts/build_visual_index.py [--rebuild] [--cache %USERPROFILE%/NarrativeVisual]

Thumbnails and the per-record embedding cache stay in --cache, outside the repository.
"""
import argparse, base64, concurrent.futures as cf, hashlib, io, json, os, sys, time, urllib.request
from datetime import datetime, timezone
from pathlib import Path

import numpy as np
import onnxruntime as ort
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
DIST = ROOT / 'dist'
MODEL = DIST / 'vendor' / 'models' / 'clip-vit-base-patch32' / 'vision_model_quantized.onnx'
OUT = DIST / 'visual'
SECTIONS = {'model', 'scene', 'material_texture', 'revit', 'hdri', 'unknown'}
REMOTE = 'https://i7amood1997-arch.github.io/Telegram-library/thumbs/'
MEAN = np.array([0.48145466, 0.4578275, 0.40821073], np.float32)
STD = np.array([0.26862954, 0.26130258, 0.27577711], np.float32)
SHARD = 20000
VERSION = 'visual-v2'


def preprocess(img: Image.Image) -> np.ndarray:
    """CLIP preprocessing, mirrored by moodboard.js: shortest edge 224 (bicubic), centre crop 224, normalise."""
    img = img.convert('RGB')
    w, h = img.size
    s = 224 / min(w, h)
    img = img.resize((max(224, round(w * s)), max(224, round(h * s))), Image.BICUBIC)
    w, h = img.size
    l, t = (w - 224) // 2, (h - 224) // 2
    a = (np.asarray(img.crop((l, t, l + 224, t + 224)), np.float32) / 255.0 - MEAN) / STD
    return a.transpose(2, 0, 1)


def fetch(path: str, cache: Path) -> Path | None:
    if path.startswith('images/'):
        p = DIST / path
        return p if p.exists() else None
    if not path.startswith(REMOTE):
        return None
    name = path[len(REMOTE):]
    p = cache / 'thumbs' / name
    if p.exists() and p.stat().st_size > 0:
        return p
    for attempt in range(4):
        try:
            req = urllib.request.Request(path, headers={'User-Agent': 'narrative-models-visual-index'})
            with urllib.request.urlopen(req, timeout=30) as r:
                data = r.read()
            if r.status == 200 and data:
                tmp = p.with_suffix('.part')
                tmp.write_bytes(data)
                tmp.replace(p)
                return p
        except Exception:
            time.sleep(1.5 * (attempt + 1))
    return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--cache', default=str(Path.home() / 'NarrativeVisual'))
    ap.add_argument('--list', default=None)
    ap.add_argument('--rebuild', action='store_true')
    ap.add_argument('--dims', type=int, default=256)
    ap.add_argument('--batch', type=int, default=64)
    ap.add_argument('--limit', type=int, default=0, help='testing: embed at most N new records')
    a = ap.parse_args()
    cache = Path(a.cache)
    (cache / 'thumbs').mkdir(parents=True, exist_ok=True)
    rows = [json.loads(l) for l in open(a.list or cache / 'visual-list.jsonl', encoding='utf-8') if l.strip()]
    rows = [r for r in rows if r[2] in SECTIONS]
    print(f'{len(rows)} records in visual sections', flush=True)

    # Per-record embedding cache (full 512-d, float16), keyed by id + image path.
    store_ids = cache / 'embeddings-ids.json'
    store_vec = cache / 'embeddings.npy'
    known = json.loads(store_ids.read_text(encoding='utf-8')) if store_ids.exists() else []
    vecs = np.load(store_vec) if store_vec.exists() else np.zeros((0, 512), np.float16)
    pos = {k: i for i, k in enumerate(known)}
    key = lambda r: r[0] + '|' + r[1]
    todo = [r for r in rows if key(r) not in pos]
    if a.limit:
        todo = todo[:a.limit]
    print(f'{len(todo)} records need an embedding', flush=True)

    if todo:
        so = ort.SessionOptions()
        so.intra_op_num_threads = os.cpu_count() or 8
        sess = ort.InferenceSession(str(MODEL), so, providers=ort.get_available_providers())
        out_name = [o.name for o in sess.get_outputs() if 'embed' in o.name][0]
        new_keys, new_vecs, missing, t0 = [], [], 0, time.time()
        pool = cf.ThreadPoolExecutor(48)
        for start in range(0, len(todo), a.batch * 8):
            chunk = todo[start:start + a.batch * 8]
            paths = list(pool.map(lambda r: fetch(r[1], cache), chunk))
            def load(rp):
                r, p = rp
                if not p:
                    return None
                try:
                    with Image.open(p) as im:
                        return preprocess(im)
                except Exception:
                    return None
            arrays = list(pool.map(load, zip(chunk, paths)))
            ok = [(r, x) for r, x in zip(chunk, arrays) if x is not None]
            missing += len(chunk) - len(ok)
            for b in range(0, len(ok), a.batch):
                part = ok[b:b + a.batch]
                emb = sess.run([out_name], {'pixel_values': np.stack([x for _, x in part])})[0]
                emb /= np.linalg.norm(emb, axis=1, keepdims=True) + 1e-8
                new_keys += [key(r) for r, _ in part]
                new_vecs.append(emb.astype(np.float16))
            done = start + len(chunk)
            rate = done / max(1e-6, time.time() - t0)
            print(f'  {done}/{len(todo)} · {rate:.0f}/s · ~{(len(todo) - done) / max(rate, 1e-6) / 60:.0f} min left · {missing} without image', flush=True)
            if done % 20000 < a.batch * 8 or done == len(todo):  # checkpoint
                vecs = np.concatenate([vecs, *new_vecs]) if new_vecs else vecs
                known += new_keys
                new_keys, new_vecs = [], []
                np.save(store_vec, vecs)
                store_ids.write_text(json.dumps(known), encoding='utf-8')
        pos = {k: i for i, k in enumerate(known)}

    # ---- website index ----
    OUT.mkdir(exist_ok=True)
    man_path = OUT / 'manifest.json'
    old = None if a.rebuild or not man_path.exists() else json.loads(man_path.read_text(encoding='utf-8'))
    have = [r for r in rows if key(r) in pos]
    full = np.stack([vecs[pos[key(r)]] for r in have]).astype(np.float32)
    if old:
        dims = old['dims']
        mean = np.frombuffer(base64.b64decode(old['mean']), np.float32)
        comps = np.fromfile(OUT / old['projection'], np.float32).reshape(512, dims)
        scale = old['scale']
        order = [i for s in old['shards'] for i in json.loads((OUT / s['ids']).read_text(encoding='utf-8'))]
    else:
        dims = a.dims
        # Uncentred projection (a rotation onto the top singular directions), with no renormalisation, so dot
        # products stay close to the original cosine similarities. Centring and renormalising dropped recall@10 from about 0.84 to 0.70.
        mean = np.zeros(512, np.float32)
        _, _, vt = np.linalg.svd(full[np.random.default_rng(1).choice(len(full), min(40000, len(full)), replace=False)], full_matrices=False)
        comps = vt[:dims].T.copy()
        red = full @ comps
        scale = float(127 / np.percentile(np.abs(red), 99.995))
        order = []
        # quality check: recall@10 of the int8 PCA index against full-precision CLIP
        rng = np.random.default_rng(7)
        q = rng.choice(len(full), min(1000, len(full)), replace=False)
        exact = np.argsort(-(full[q] @ full.T), axis=1)[:, 1:11]
        approx_vecs = np.clip(np.round(red * scale), -127, 127)
        approx = np.argsort(-(approx_vecs[q] @ approx_vecs.T), axis=1)[:, 1:11]
        recall = np.mean([len(set(e) & set(p)) / 10 for e, p in zip(exact, approx)])
        print(f'PCA {dims}-d int8 recall@10 vs full CLIP: {recall:.3f}', flush=True)
    by_id = {r[0]: r for r in have}
    seen = set(order)
    order += [r[0] for r in have if r[0] not in seen]
    order = [i for i in order if i in by_id]  # withdrawn records drop out on rewrite
    mat = np.stack([vecs[pos[key(by_id[i])]] for i in order]).astype(np.float32)
    red = (mat - mean) @ comps
    q8 = np.clip(np.round(red * scale), -127, 127).astype(np.int8)

    for f in OUT.glob('vec-*.bin'):
        f.unlink()
    for f in OUT.glob('ids-*.json'):
        f.unlink()
    comps.astype(np.float32).tofile(OUT / 'projection.bin')
    shards = []
    for k, s in enumerate(range(0, len(order), SHARD)):
        ids = order[s:s + SHARD]
        (OUT / f'vec-{k:03d}.bin').write_bytes(q8[s:s + SHARD].tobytes())
        (OUT / f'ids-{k:03d}.json').write_text(json.dumps(ids, separators=(',', ':')), encoding='utf-8')
        shards.append({'vectors': f'vec-{k:03d}.bin', 'ids': f'ids-{k:03d}.json', 'count': len(ids),
                       'sha256': hashlib.sha256(q8[s:s + SHARD].tobytes()).hexdigest()})
    sections = {}
    for i in order:
        sections[by_id[i][2]] = sections.get(by_id[i][2], 0) + 1
    manifest = {
        'version': VERSION, 'model': 'clip-vit-base-patch32/vision_model_quantized.onnx',
        'preprocess': {'shortestEdge': 224, 'crop': 224, 'mean': MEAN.tolist(), 'std': STD.tolist()},
        'dims': dims, 'scale': scale, 'mean': base64.b64encode(mean.astype(np.float32).tobytes()).decode(),
        'projection': 'projection.bin', 'count': len(order), 'sections': sections, 'shards': shards,
        'builtAt': datetime.now(timezone.utc).isoformat(timespec='seconds'),
    }
    man_path.write_text(json.dumps(manifest, indent=1), encoding='utf-8')
    size = sum(f.stat().st_size for f in OUT.iterdir())
    print(f'wrote dist/visual: {len(order)} vectors, {dims}-d int8, {len(shards)} shards, {size / 1e6:.1f} MB', flush=True)


if __name__ == '__main__':
    sys.exit(main())
