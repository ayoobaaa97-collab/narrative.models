"""Import Telegram Desktop JSON exports into the private visual model catalogue.

Usage: python import_exports.py EXPORT_DIR... --manifest channels_manifest.json
       --output-dir staging --existing dist/catalog.json
Use --output-dir dist only when ready to update the website assets.
The manifest supplies proven usernames; none are inferred from captions.
"""
from __future__ import annotations

import argparse
import copy
import hashlib
import json
import re
import shutil
import tempfile
from collections import Counter
from datetime import datetime, timezone
from pathlib import Path

from PIL import Image, ImageOps, ImageDraw

MODEL_ID = re.compile(r"(?<![\w.])\d{5,10}\.[a-fA-F0-9]{8,20}(?![\w])")
ARCHIVE = re.compile(r"\.(?:zip|rar|7z)(?:\.\d+)?$", re.I)
RULES = [
    ("Sofas", r"sofa|sectional|диван|كنب"),
    ("Beds", r"\bbed\b|headboard|кроват|سرير"),
    ("Chairs", r"chair|stool|pouf|ottoman|\bbench\b|кресл|стул|стуль|табурет|пуф|скамей|كرسي"),
    ("Storage", r"wardrobe|cabinet|shelving|shelf|shelves|dresser|console|шкаф|комод|тумб|стеллаж|خزان"),
    ("Decor", r"\b(tableware|sculpture|candlestick|vase|decorative|decor|mirror|rug|carpet|curtain|candle)\b"),
    ("Tables", r"\btable\b|\bdesk\b|стол|طاول"),
    ("Lighting", r"lamp|light|pendant|chandelier|sconce|люстр|светиль|освещен|потолочн[а-я]*св|подвесн[а-я]*св|настольн[а-я]*св|торшер|\bбра\b|إضاءة"),
    ("Plants", r"plant|flower|olive|bouquet|\btree\d*\b|растени|дерев"),
    ("Bathroom", r"\bbathroom\b|washbasin|bathtub|\btoilet\b|\bshower\b|санузел|умывальник|унитаз|\bванна\b"),
    ("Kitchen", r"\bkitchen\b|кухн"),
]
# Exact source taxonomy translations. Generic room tags do not establish that
# an asset is a complete scene; object-specific tags can establish model type.
RUSSIAN_CATEGORY_TAGS = {
    "Sofas": {"диваны"},
    "Beds": {"кровати", "кроватидет"},
    "Chairs": {"кресла", "стулья", "пуфы", "табуреты", "скамейки"},
    "Tables": {"столы", "cтолистул", "столистул", "столыистульядет", "туалетныйстолик"},
    "Storage": {"шкафы", "шкафыдет", "тумбыикомоды", "стеллаж", "твстенка"},
    "Lighting": {"освещение", "потолочныйсв", "подвеснойсв", "бра", "торшеры", "настольныйсв", "техническийсв", "встроенныйсв", "светильники", "люстры"},
    "Plants": {"растения", "деревья", "букеты", "кусты", "трава"},
    "Bathroom": {"санузел", "декордлясанузла", "мебельсу", "умывальники", "смесительсу", "ванна", "унитазибиде"},
    "Kitchen": {"кухня", "кухни", "техникакух", "мелочидлякухни", "смесителькух"},
    "Decor": {"декор", "декоративныйнабор", "шторы", "ковры", "скульптуры", "зеркала", "подушки", "вазы", "багеты", "лепнина", "картины", "посуда", "едаинапитки"},
}
OBJECT_ONLY_TAGS = set().union(*(tags for category, tags in RUSSIAN_CATEGORY_TAGS.items() if category not in ("Bathroom", "Kitchen"))) | {
    "мебель", "другаямягкаямебель", "офиснаямебель", "умывальники", "смесительсу", "ванна", "унитазибиде", "смесителькух", "техникакух", "мелочидлякухни", "двери", "игрушки", "транспорт", "бытоваятехника", "компьютеры", "камин"
}


def source_hashtags(caption):
    return {re.sub(r"[\W_]+", "", tag.casefold()) for tag in re.findall(r"#([^\s#]+)", caption)}


def hashtag_category(caption):
    tags = source_hashtags(caption)
    return next((category for category, known in RUSSIAN_CATEGORY_TAGS.items() if tags & known), None)
TAG_RULES = [("Wood", r"wood|timber|oak|walnut"), ("Fabric", r"fabric|boucle|upholster"),
             ("Stone", r"marble|stone|travertine"), ("Metal", r"metal|steel|brass"),
             ("Leather", "leather"), ("Modern", "modern"), ("Minimal", "minimal"),
             ("Outdoor", "outdoor")]


def flatten(value):
    if isinstance(value, str):
        return value
    if isinstance(value, list):
        return "".join(flatten(x) for x in value)
    if isinstance(value, dict):
        return str(value.get("text", ""))
    return ""


def read_json(path):
    return json.loads(Path(path).read_text("utf-8-sig"))


def urls(message):
    found = set(re.findall(r"https?://[^\s<>]+", flatten(message.get("text", ""))))
    for entity in message.get("text_entities", []):
        href = entity.get("href")
        if href:
            found.add(href)
    for entity in message.get("text", []) if isinstance(message.get("text"), list) else []:
        if isinstance(entity, dict) and entity.get("href"):
            found.add(entity["href"])
    return sorted(found)


def model_ids(text):
    return sorted({m.lower() for m in MODEL_ID.findall(text)})


def numeric_source_ids(text):
    """Explicit source-labelled ids only; dimensions/prices never qualify."""
    return sorted(set(re.findall(r"\b(?:model\s*id|id)[\s_:#-]*(\d{5,10})\b", text, re.I)))


def title_from_caption(caption):
    for line in caption.splitlines():
        line = MODEL_ID.sub("", re.sub(r"https?://\S+|#\S+", "", line))
        line = "".join(c for c in line if c.isalnum() or c in " -&.,()'/+")
        line = re.sub(r"\s+", " ", line).strip(" -.,")
        if not line or re.fullmatch(r"[\W\d_]+", line):
            continue
        if re.fullmatch(r"(?:download|скачать|تحميل|nook studio|nook design|corona|vray|v ray|pro|free)", line, re.I):
            continue
        return line[:180], False
    return "", True


TECHNICAL_LINE = re.compile(r"^(?:(?:model\s*(?:lighting|texture|version|style)|texture\s*mapping)(?:\s*[:\-]|\s+)|(?:lighting|light|material\s*map|compatibility|renderer|render|file\s*size|release\s*date|cameras?|format|platform|size)\s*[:\-])", re.I)
BOILERPLATE_TITLE = re.compile(r"^(?:(?:premium\s+|corona\s+|vray\s+|3dsmax\s+pro\s+)?scenes?\s+(?:available|paid)|model\s+available|3dsmax\s+(?:models|library)\s+available|exterior\s+assets\s+available|pro\s+scenes\s+group\s+access|model\s+version)", re.I)
ASSET_TYPES = {"model", "scene", "material_texture", "hdri", "revit", "app", "course", "plugin_script", "unknown"}


def classification_caption(caption):
    """Rendering setup describes file capabilities, not the depicted furniture."""
    kept = []
    for line in caption.splitlines():
        normalized = re.sub(r"^[^\w#]+", "", line.strip())
        if not TECHNICAL_LINE.match(normalized):
            kept.append(line)
    return "\n".join(kept)


def classification_title(title):
    normalized = re.sub(r"^[^\w#]+", "", title.strip())
    if TECHNICAL_LINE.match(normalized) or BOILERPLATE_TITLE.match(normalized) or normalized.startswith("Unnamed model"):
        return ""
    return normalized


def explicit_asset_kind(title, caption, archive_names=""):
    """Identify non-furniture kinds only from explicit primary-post evidence."""
    tags = source_hashtags(classification_caption(caption))
    title = title.strip()
    files = archive_names or ""
    if re.search(r"\b(?:training|masterclass|tutorial|course)\b", title, re.I) or re.match(r"\s*m[oó]dulo[\s-]*\d+\b", title, re.I):
        return "course", "Explicit course/training title"
    if tags & {"hdri", "hdrimap", "hdriandsky"} or re.search(r"^(?:\d+[\s-]+)?HDRI\b|\bHDRI\s+(?:pack|maps?|collection|sky|panorama)\b", title, re.I) or re.search(r"\.hdr\b|\.exr\b", files, re.I):
        return "hdri", "Explicit HDRI/environment-map label or filename"
    if re.search(r"\.rfa\b|\.rvt\b", files, re.I):
        return "revit", "Explicit Revit family/project filename"
    if re.search(r"\b(?:maxscript|plugin|plug-in|MCG)\b|\.(?:ms|mcr|mse|py)\b", title + " " + files, re.I) or tags & {"maxscript", "plugins", "plugin", "mcg", "scripts"}:
        return "plugin_script", "Explicit plugin/script label or filename"
    if re.search(r"\.(?:exe|msi|apk|dmg)\b", files, re.I) or re.search(r"\b(?:installer|setup|portable)\b", title, re.I):
        return "app", "Explicit application/installer title or filename"
    if tags & {"материалы", "текстуры", "textures", "materials", "pbrtextures", "pbrmaterials"} or re.search(r"\b(?:texture\s*(?:pack|set)|material\s*(?:pack|library)|PBR\s+(?:materials|textures))\b|\.(?:sbsar|sbs|mat)\b", title + " " + files, re.I):
        return "material_texture", "Explicit material/texture label or filename"
    return None, ""


def infer_rooms(title, caption):
    text = classification_title(title) + "\n" + classification_caption(caption)
    rules = [("Living Room", r"living\s*room|гостин"), ("Dining Room", r"dining\s*room|dining\s+area|столов"),
             ("Bedroom", r"\bbedroom\b|спальн"), ("Kitchen", r"\bkitchen\b|кухн"),
             ("Bathroom", r"\bbathroom\b|санузел"), ("Entrance", r"\bhallway\b|\bentrance\b|прихож"),
             ("Office", r"\boffice\b|work\s*space|офис"), ("Exterior", r"\bexterior\b|\boutdoor\b|экстерьер")]
    return [room for room, regex in rules if re.search(regex, text, re.I)]


def enrich_classification(item):
    """Add auditable classification without pretending every photo was reviewed."""
    review = item.get("visualReview", {})
    title = classification_title(item.get("name", ""))
    caption = classification_caption(item.get("caption", ""))
    evidence = []
    asset_kind, kind_reason = explicit_asset_kind(title, item.get("caption", ""), item.get("archives", ""))
    technical_lighting = any(re.search(r"^(?:model\s*lighting\b|lighting\s*[:\-]|light\s*[:\-])", re.sub(r"^[^\w#]+", "", line.strip()), re.I) for line in item.get("caption", "").splitlines())
    visual = bool(review.get("reviewed") or review.get("reviewBasis") or str(review.get("reason", "")).startswith("Visual review:"))
    if visual:
        kind = review.get("assetType") or {"Full scene": "scene", "Individual model": "model", "Unclassified": "unknown"}.get(item.get("type"), "unknown")
        evidence.append({"kind": "visual_review", "text": review.get("reason", "Actual preview reviewed; archive contents not verified")})
        confidence = review.get("classificationConfidence") or ("medium" if kind == "unknown" else "high")
    elif asset_kind:
        kind = asset_kind
        evidence.append({"kind": "source_label", "text": kind_reason})
        confidence = "medium"
    elif item.get("type") == "Full scene":
        kind = "scene"
        evidence.append({"kind": "source_inference", "text": "Source scene classification retained; the preview has not been individually reviewed"})
        confidence = "medium" if title and re.search(r"\bscene\b|\binterior\b", title, re.I) else "low"
    elif item.get("type") == "Individual model":
        # A known lighting false positive must not survive merely because an
        # old classifier treated 'Model lighting: Corona light' as a lamp.
        clean_category = category_for(title, caption)
        if technical_lighting and item.get("category") == "Lighting" and clean_category != "Lighting":
            kind = "unknown"
            item["type"] = "Unclassified"
            item["category"] = "Other"
            evidence.append({"kind": "metadata_correction", "text": "Rendering-light setup is not evidence of a lighting product; subject needs review"})
            confidence = "low"
        else:
            kind = "model"
            evidence.append({"kind": "source_hashtag", "text": "Product category inferred from source title/taxonomy; not individually visually reviewed"})
            confidence = "medium" if item.get("category") != "Other" else "low"
    else:
        kind = "unknown"
        evidence.append({"kind": "inference", "text": "Insufficient evidence to establish asset kind or preview scope"})
        confidence = "low"
    if review.get("assetType") in ASSET_TYPES:
        kind = review["assetType"]
    item["assetType"] = kind
    if asset_kind and not visual:
        category = {"material_texture": "Materials", "hdri": "Environment Maps", "revit": "Revit Assets", "app": "Applications", "course": "Training", "plugin_script": "Plugins & Scripts"}[asset_kind]
        item["category"] = category
        item["type"] = "Unclassified"
    category = review.get("category") or item.get("category", "Other")
    subcategory = review.get("subcategory")
    if review.get("taxonomy"):
        category = review["taxonomy"].get("category", category)
        subcategory = review["taxonomy"].get("subcategory", subcategory)
    item["category"] = category
    item["taxonomy"] = {"category": category, "subcategory": subcategory or None}
    room = review.get("room")
    if isinstance(room, str):
        room = [room]
    item["room"] = room if isinstance(room, list) else infer_rooms(item.get("name", ""), item.get("caption", ""))
    item["roomEvidence"] = "visual_review" if review.get("room") else "source_caption" if item["room"] else "unavailable"
    item["collection"] = bool(review.get("collection", item.get("collection", False)))
    item["previewScope"] = review.get("previewScope") or ("whole_scene" if visual and kind == "scene" else "collection" if item["collection"] else "isolated_asset" if visual and kind == "model" else "unknown")
    item["reviewStatus"] = "reviewed" if visual and kind != "unknown" else "source_classified" if confidence == "medium" and kind != "unknown" else "needs_review"
    if not visual and kind in {"model", "unknown"} and category in {"Other", "Kitchen", "Bathroom"}:
        item["reviewStatus"] = "needs_review"
        confidence = "low"
        evidence.append({"kind": "inference", "text": "Room/context or broad Other label does not establish a specific product taxonomy"})
    if item.get("identityConflict") or item["previewScope"] == "detail" or item.get("attributionReviewRequired") or review.get("attributionReviewRequired"):
        item["reviewStatus"] = "needs_review"
        confidence = "medium" if visual else "low"
    item["classificationConfidence"] = confidence
    item["classificationEvidence"] = evidence
    item["classificationConfidenceScope"] = "Preview asset type/taxonomy only; not product identity or archive completeness"
    item["archiveContentsVerified"] = False
    if kind == "scene":
        item["type"] = "Full scene"
    elif kind == "model":
        item["type"] = "Individual model"
    else:
        item["type"] = "Unclassified"
    # Capability tags remain source claims and are separate from product kinds.
    raw = item.get("caption", "")
    item["renderers"] = [label for label, pattern in [("Corona", r"\bcorona\b"), ("V-Ray", r"\bv-?ray\b"), ("Enscape", r"\benscape\b"), ("FStorm", r"\bfstorm") ] if re.search(pattern, raw, re.I)]
    return item


def category_for(title, caption):
    title = classification_title(title)
    caption = classification_caption(caption)
    if asset_type(title, "") == "Full scene":
        return "Full scenes"
    for category, pattern in RULES:
        if re.search(pattern, title, re.I):
            return category
    translated_category = hashtag_category(caption)
    if translated_category:
        return translated_category
    for category, pattern in RULES:
        if re.search(pattern, caption, re.I):
            return category
    return "Other"


def asset_type(title, caption):
    title = classification_title(title)
    caption = classification_caption(caption)
    # A room name alone can describe a single bed/table; require scene evidence.
    text = title + "\n" + caption
    if re.search(r"\bscenes?\b|сцен[аыу]|مشهد كامل|сцена", title, re.I):
        return "Full scene"
    if re.search(r"\b\d+\s+scenes?\s+in\s+the\s+set\b|\b(?:full|complete|interior)\s+scene\b", caption, re.I):
        return "Full scene"
    if re.search(r"bedroom interior|living room interior|apartment interior|restaurant interior|kitchen interior|bathroom interior", title, re.I):
        return "Full scene"
    if re.search(r"(?:model\s+(?:bedroom|living room|apartment)|(?:bedroom|living room|apartment)\s+(?:interior\s+)?model)", title, re.I):
        return "Full scene"
    if re.search(r"\b(?:bedroom|living room|apartment|villa|cafe|balcony)\b", title, re.I) and re.search(r"format\s*:\s*sketchup|all textures are present|lighting is set", caption, re.I):
        return "Full scene"
    if source_hashtags(caption) & OBJECT_ONLY_TAGS:
        return "Individual model"
    # Room category labels alone cannot distinguish a furnishing assembly from
    # a furnished room. Keep those uncertain rather than claiming a full scene.
    return "Individual model" if any(re.search(pattern, candidate, re.I) for candidate in (title, caption) for category, pattern in RULES if category not in ("Bathroom", "Kitchen")) else "Unclassified"


def nonasset_reason(title, caption):
    """Reject explicit nonasset material; never reject a photo merely for no id."""
    if re.search(r"trading signals|pocket\s*option|binary\s*options|generate passive income", title + "\n" + caption, re.I):
        return "Explicit trading advertisement"
    if re.match(r"\s*m[oó]dulo[\s-]*\d+\b", title, re.I):
        return "Educational course module"
    # A real model may include a linked tutorial in its long description. Limit
    # title rules to posts without an explicit model id and keep that model.
    if not model_ids(caption):
        if re.search(r"training|masterclass|tutorial|\bcourse\b|курс|урок|دورة|تدريب", title, re.I):
            return "Explicit training/course title"
        if re.search(r"category\s*:\s*#learn\b|category[^\n]{0,30}#learn\b", caption, re.I):
            return "Explicit learning category"
        if re.search(r"what will i learn in this course|learn in this (?:course|training)", caption, re.I):
            return "Explicit course syllabus"
        if re.match(r"\s*(?:how to\b|some useful architectural definitions\b)", title, re.I):
            return "Educational explainer"
        if re.search(r"do you enjoy my content|send stars on telegram", title + "\n" + caption, re.I) and not re.search(r"\bmodel\b|\bscene\b|\.zip|\.rar", caption, re.I):
            return "Channel support promotion"
        asset_delivery = re.search(r"format\s*:|download|\.(?:max|zip|rar|skp)\b", caption, re.I)
        if not asset_delivery and (re.search(r"^#[^\n]*\bnews\b|#ArchitectureNews\b", caption, re.I) or (re.search(r"\bOpening\s+20\d{2}\b", caption, re.I) and re.search(r"Designed by", caption, re.I))):
            return "Explicit architecture/design news article"
    return ""


def reviewed_overrides(path):
    data = read_json(path) if path else {}
    overrides = data.get("models", {})
    if not isinstance(overrides, dict):
        raise ValueError("Review overrides require a models object keyed by stable catalogue id")
    for ident, row in overrides.items():
        if row.get("decision", "include") not in ("include", "exclude"):
            raise ValueError(f"Invalid reviewed decision for {ident}")
        if row.get("decision") == "exclude" and not row.get("reason"):
            raise ValueError(f"Reviewed exclusion requires a reason for {ident}")
        if row.get("type") and row["type"] not in ("Full scene", "Individual model", "Unclassified"):
            raise ValueError(f"Invalid reviewed asset type for {ident}")
        if row.get("assetType") and row["assetType"] not in ASSET_TYPES:
            raise ValueError(f"Invalid structured asset type for {ident}")
    return overrides


def apply_review(item, review):
    if not review:
        return
    for key in ("name", "category", "type", "assetType", "subcategory", "room", "previewScope", "collection", "classificationConfidence", "attributionReviewRequired", "attributionReviewNote"):
        if key in review and review[key] is not None:
            item[key] = review[key]
    if item.get("type") == "Full scene":
        item["category"] = "Full scenes"
    item["visualReview"] = dict(review)


def identity_split_rules(path):
    return read_json(path).get("identitySplits", []) if path else []


def split_identity_conflicts(items, rules):
    """Approved source-specific splits; never alias a legacy selection to all peers."""
    for rule in rules:
        branch_ids = {b["id"] for b in rule["branches"]}
        wanted = {(str(rule["channelId"]), m) for b in rule["branches"] for m in b["messageIds"]}
        candidates = [x for x in items if x["id"] in branch_ids or any((str(s.get("channelId")), s.get("messageId")) in wanted for s in x.get("sources", []))]
        if not candidates:
            continue
        template = next((x for x in candidates if x["id"] == rule["legacyId"]), candidates[0])
        source_map = {(str(s.get("channelId")), s.get("messageId")): copy.deepcopy(s) for x in candidates for s in x.get("sources", [])}
        hash_branch = {}
        for branch in rule["branches"]:
            for mid in branch["messageIds"]:
                source = source_map.get((str(rule["channelId"]), mid))
                if source and source.get("imageSha256"):
                    hash_branch[source["imageSha256"]] = branch["id"]
        buckets = {b["id"]: [] for b in rule["branches"]}
        assigned = set()
        for key, source in source_map.items():
            direct = next((b["id"] for b in rule["branches"] if key == (str(rule["channelId"]), source.get("messageId")) and source.get("messageId") in b["messageIds"]), None)
            branch_id = direct or hash_branch.get(source.get("imageSha256"))
            if branch_id:
                buckets[branch_id].append(source)
                assigned.add(key)
        replacements = []
        for branch in rule["branches"]:
            sources = buckets[branch["id"]]
            if not sources:
                continue
            old = next((x for x in candidates if x["id"] == branch["id"]), template)
            item = copy.deepcopy(old)
            primary = next((s for s in sources if s.get("messageId") == branch["messageIds"][0]), sources[0])
            for source in sources:
                allowed = set(branch.get("archiveMessageIds", []))
                accepted, rejected = [], list(source.get("unverifiedArchiveCandidates", []))
                for archive in source.get("archiveLinks", []):
                    if archive.get("messageId") in allowed:
                        link = dict(archive)
                        link["associationEvidence"] = "explicit_archive_post_link"
                        accepted.append(link)
                    else:
                        candidate = dict(archive)
                        candidate["associationStatus"] = "Unverified because the claimed model ID is conflicted"
                        unique_append(rejected, candidate)
                source["archiveLinks"] = accepted
                source["unverifiedArchiveCandidates"] = rejected
                source["identityConflict"] = True
                source["claimedModelIds"] = [rule["claimedId"]]
                source["modelIdStatus"] = "conflicted"
            item.update(id=branch["id"], ref=old.get("ref") if branch["id"] == rule["legacyId"] else f"CH{rule['channelId']}-M{branch['messageIds'][0]}",
                        name=branch["name"], image=primary.get("image") or old.get("image", ""), source=primary["source"],
                        caption=primary.get("caption", ""), date=primary.get("date", old.get("date", "")),
                        sources=sources, imageHashes=sorted({s["imageSha256"] for s in sources if s.get("imageSha256")}),
                        claimedModelIds=[rule["claimedId"]], modelIds=[rule["claimedId"]], modelIdStatus="conflicted",
                        identityConflict=True, identityConflictGroup=rule["legacyId"], identityConflictReason=rule["reason"],
                        identityConflictPeers=sorted(branch_ids - {branch["id"]}), sourceModelIdsVerified=False)
            item["archives"] = " | ".join(dict.fromkeys(a["filename"] for s in sources for a in s.get("archiveLinks", [])))
            item["downloadStatus"] = "Archive linked" if item["archives"] else "Archive not verified"
            item["tags"] = [tag for tag, pattern in TAG_RULES if re.search(pattern, item["caption"], re.I)]
            apply_review(item, branch["review"])
            replacements.append(item)
        # Future unrelated photos bearing the same disputed id remain separate,
        # rather than being assigned to either approved branch by adjacency.
        for original in candidates:
            remaining = [s for s in original.get("sources", []) if (str(s.get("channelId")), s.get("messageId")) not in assigned]
            if remaining:
                item = copy.deepcopy(original)
                first = remaining[0]
                if item["id"] in branch_ids:
                    item["id"] = f"ch{first['channelId']}-m{first['messageId']}"
                item["sources"] = remaining
                item["identityConflict"] = True
                item["identityConflictGroup"] = rule["legacyId"]
                item["claimedModelIds"] = [rule["claimedId"]]
                replacements.append(item)
        candidate_ids = {x["id"] for x in candidates}
        items = [x for x in items if x["id"] not in candidate_ids] + replacements
    return items


def safe_asset(export_dir, relative):
    root = export_dir.resolve()
    target = (root / relative).resolve()
    try:
        target.relative_to(root)
    except ValueError:
        return None
    return target if target.is_file() else None


def normalized_name(text):
    name = Path(text).name
    name = re.sub(r"\.(zip|rar|7z)(?:\.\d+)?$", "", name, flags=re.I)
    return re.sub(r"[^\w]+", " ", name.lower()).strip()


def channel_link(config, message_id):
    username = str(config.get("username", "")).lstrip("@")
    if username:
        if not re.fullmatch(r"[A-Za-z0-9_]{4,64}", username):
            raise ValueError("Invalid proven username in manifest")
        return f"https://t.me/{username}/{message_id}"
    # Telegram Desktop's numeric channel id supports the standard member-only link.
    # Use only when explicitly enabled, since not every export id is a channel id.
    if config.get("private_link_id"):
        numeric = str(config["private_link_id"])
        if not numeric.isdigit():
            raise ValueError("private_link_id must be the verified Telegram /c/ id")
        return f"https://t.me/c/{numeric}/{message_id}"
    return ""


def unique_append(values, value):
    if value not in values:
        values.append(value)


def load_manifest(path):
    data = read_json(path) if path else {}
    rows = data.get("channels", []) if isinstance(data, dict) else data
    return {str(row["id"]): row for row in rows}


def parse_partial_channel(text):
    """Read only complete messages from a truncated single-channel export.

    JSON decoding, rather than brace counting or a regex, preserves captions
    containing quotes, brackets and nested entities. Account exports are refused.
    """
    decoder = json.JSONDecoder()
    pos = 0

    def whitespace(index):
        while index < len(text) and text[index].isspace():
            index += 1
        return index

    pos = whitespace(pos)
    if text[pos:pos + 1] != "{":
        raise ValueError("Partial import requires a single-channel JSON object")
    pos += 1
    header = {}
    while True:
        pos = whitespace(pos)
        key, pos = decoder.raw_decode(text, pos)
        pos = whitespace(pos)
        if text[pos:pos + 1] != ":":
            raise ValueError("Incomplete export header")
        pos = whitespace(pos + 1)
        if key == "messages":
            if text[pos:pos + 1] != "[" or not header.get("id"):
                raise ValueError("Partial import requires a channel id and messages array")
            pos += 1
            messages = []
            while True:
                pos = whitespace(pos)
                if text[pos:pos + 1] in ("", "]"):
                    break
                try:
                    message, end = decoder.raw_decode(text, pos)
                except json.JSONDecodeError:
                    break  # Never retain an incomplete trailing message.
                if not isinstance(message, dict):
                    raise ValueError("Unexpected non-object in channel messages")
                messages.append(message)
                pos = whitespace(end)
                if text[pos:pos + 1] != ",":
                    break
                pos += 1
            return dict(header, messages=messages, _partial_export=True)
        value, pos = decoder.raw_decode(text, pos)
        if key == "chats":
            raise ValueError("Partial account exports are unsupported; export a single channel")
        header[key] = value
        pos = whitespace(pos)
        if text[pos:pos + 1] != ",":
            raise ValueError("Partial export has no complete messages header")
        pos += 1


def export_chats(export_path, allow_partial=False):
    p = Path(export_path).resolve()
    if p.is_dir():
        p = p / "result.json"
    raw = p.read_bytes()
    # Parse an immutable scratch snapshot, never an actively appended file.
    scratch_root = Path(__file__).resolve().parents[2] / "tmp" / "telegram-import-snapshots"
    scratch_root.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="snapshot-", dir=scratch_root) as scratch:
        snapshot = Path(scratch) / "result.json"
        snapshot.write_bytes(raw)
        try:
            text = snapshot.read_text("utf-8-sig")
        except UnicodeDecodeError as error:
            if not allow_partial or error.end != len(raw) or error.reason != "unexpected end of data":
                raise
            text = raw[:error.start].decode("utf-8-sig")
        try:
            data = json.loads(text)
        except json.JSONDecodeError:
            if not allow_partial:
                raise
            data = parse_partial_channel(text)
        data["_snapshot_sha256"] = hashlib.sha256(raw).hexdigest()
        data["_snapshot_bytes"] = len(raw)
    if "messages" in data:
        yield p.parent, data
    else:
        for chat in data.get("chats", {}).get("list", []):
            yield p.parent, chat


def write_preview(source, destination):
    destination.parent.mkdir(parents=True, exist_ok=True)
    if destination.is_file():
        try:
            with Image.open(destination) as existing:
                existing.verify()
            return  # Content-addressed filename already has a valid thumbnail.
        except (OSError, ValueError):
            pass
    with Image.open(source) as img:
        img = ImageOps.exif_transpose(img).convert("RGB")
        img.thumbnail((600, 600))
        if destination.suffix.lower() == ".webp":
            img.save(destination, "WEBP", quality=80, method=4)
        else:
            img.save(destination, "JPEG", quality=86, optimize=True)


def preview_filename(output, stem, preferred_format):
    # Preserve the root's optimized assets instead of regenerating JPEG copies
    # when reimporting an unchanged source photo.
    for extension in ("webp", "jpg"):
        candidate = f"images/{stem}.{extension}"
        if (output / candidate).is_file():
            try:
                with Image.open(output / candidate) as image:
                    image.verify()
                return candidate
            except (OSError, ValueError):
                pass
    return f"images/{stem}.{preferred_format}"


def import_catalog(args):
    output = Path(args.output_dir).resolve()
    output.mkdir(parents=True, exist_ok=True)
    (output / "images").mkdir(exist_ok=True)
    existing_path = Path(args.existing).resolve()
    prior = read_json(existing_path) if existing_path.exists() else {"models": []}
    items = prior.get("models", [])
    manifest = load_manifest(args.manifest)
    overrides = reviewed_overrides(getattr(args, "overrides", None))
    splits = identity_split_rules(getattr(args, "overrides", None))
    conflicted_ids = {rule["claimedId"] for rule in splits}
    items = split_identity_conflicts(items, splits)
    audit_file = (existing_path.parent.parent / "import_audit" if existing_path.parent.name == "dist" else existing_path.parent / "audit") / "excluded_items.json"
    rejected = read_json(audit_file).get("items", []) if audit_file.exists() else []
    for rejection in rejected:
        saved_review = rejection.get("visualReview", {})
        if saved_review.get("decision") == "exclude":
            overrides.setdefault(rejection["id"], saved_review)
    excluded_hashes = {r["imageSha256"] for r in rejected if r.get("imageSha256")}
    keep = []
    for item in items:
        review = overrides.get(item["id"], item.get("visualReview", {}))
        reason = str(review["reason"]) if review.get("decision") == "exclude" else "" if review.get("decision") == "include" else nonasset_reason(item.get("name", ""), item.get("caption", ""))
        if reason:
            rejected.append({"id": item["id"], "name": item.get("name", ""), "reason": reason,
                             "channel": item.get("channel", ""), "source": item.get("source", ""),
                             "caption": item.get("caption", ""), "sources": item.get("sources", []),
                             "image": item.get("image", ""), "scope": "previous_catalogue_record",
                             "visualReview": review})
            excluded_hashes.update(item.get("imageHashes", []))
        else:
            # Reclassify legacy trial records with the improved scene rules.
            item["type"] = asset_type(item.get("name", ""), item.get("caption", ""))
            if item["type"] == "Full scene":
                item["category"] = "Full scenes"
            apply_review(item, review)
            keep.append(item)
    items = keep
    by_model_id, by_hash, by_message, by_message_key, by_scoped_source_id = {}, {}, {}, {}, {}
    for item in items:
        explicit = item.setdefault("modelIds", model_ids(item.get("id", "")))
        if len(explicit) == 1 and explicit[0] not in conflicted_ids and not item.get("identityConflict"):
            by_model_id[explicit[0]] = item
        for digest in item.get("imageHashes", []):
            by_hash[digest] = item
        item.setdefault("sources", [])
        old_source = item.get("source", "")
        if old_source and not any(s.get("source") == old_source for s in item["sources"]):
            item["sources"].append({"channel": item.get("channel", ""), "source": old_source,
                                    "previewLink": old_source, "archiveLinks": [],
                                    "linkStatus": "retained_from_previous_import"})
        for source in item["sources"]:
            if source.get("source"):
                by_message[source["source"]] = item
            if source.get("channelId") and source.get("messageId") is not None:
                by_message_key[(str(source["channelId"]), source["messageId"])] = item
            if source.get("sourceModelIdsVerified") and len(source.get("sourceModelIds", [])) == 1:
                by_scoped_source_id[(str(source["channelId"]), source["sourceModelIds"][0])] = item
        # Staging must remain independently usable, including existing previews.
        image_paths = {item.get("image", "")} | {source.get("image", "") for source in item["sources"]}
        for image in image_paths:
            old_asset = safe_asset(existing_path.parent, image) if image else None
            if old_asset and output != existing_path.parent:
                destination = output / image
                destination.parent.mkdir(parents=True, exist_ok=True)
                if not destination.exists():
                    shutil.copy2(old_asset, destination)

    previous_channels = existing_path.parent / "channels.json"
    channel_rows = {str(row.get("id") or "name:" + row.get("name", "")): row for row in read_json(previous_channels).get("channels", [])} if previous_channels.exists() else {}
    imported_count = skipped_services = missing_images = 0
    for supplied in args.exports:
        for base, chat in export_chats(supplied, getattr(args, "allow_partial", False)):
            cid = str(chat.get("id", ""))
            config = manifest.get(cid)
            if config is None:
                raise ValueError(f"Channel {chat.get('name', cid)!r} ({cid}) is absent from manifest; explicitly include it before import")
            channel = str(config.get("name") or chat.get("name") or cid)
            messages = chat.get("messages", [])
            archives = []
            numeric_ids_allowed = bool(config.get("allow_numeric_source_ids"))
            photo_titles = Counter(normalized_name(title_from_caption(flatten(m.get("text", "")))[0])
                                   for m in messages if m.get("photo") and m.get("type") != "service")
            preview_count = unavailable = excluded_previews = 0
            for message in messages:
                filename = str(message.get("file_name") or message.get("file") or "")
                if ARCHIVE.search(filename):
                    text = flatten(message.get("text", ""))
                    scoped_ids = numeric_source_ids(filename + " " + text) if numeric_ids_allowed else []
                    archive_stem = normalized_name(filename).replace(" ", "")
                    if numeric_ids_allowed and re.fullmatch(r"\d{5,10}", archive_stem):
                        unique_append(scoped_ids, archive_stem)
                    archives.append({"filename": Path(filename).name, "messageId": message["id"],
                                     "source": channel_link(config, message["id"]),
                                     "ids": model_ids(filename + " " + text), "sourceIds": scoped_ids, "urls": urls(message)})
            for message in messages:
                if not message.get("photo"):
                    continue
                if message.get("type") == "service":
                    skipped_services += 1
                    continue
                preview_count += 1
                caption = flatten(message.get("text", ""))
                explicit = model_ids(caption)
                source_model_ids = numeric_source_ids(caption) if numeric_ids_allowed else []
                title, name_missing = title_from_caption(caption)
                preview_link = channel_link(config, message["id"])
                original = str(message["photo"])
                asset = safe_asset(base, original)
                digest = hashlib.sha256(asset.read_bytes()).hexdigest() if asset else ""
                review = overrides.get(f"ch{cid}-m{message['id']}", overrides.get(explicit[0], {}) if len(explicit) == 1 else {})
                reason = str(review["reason"]) if review.get("decision") == "exclude" else "" if review.get("decision") == "include" else nonasset_reason(title, caption)
                if not reason and review.get("decision") != "include" and digest in excluded_hashes:
                    reason = "Identical photo to explicitly excluded nonasset post"
                if reason:
                    excluded_previews += 1
                    if digest:
                        excluded_hashes.add(digest)
                    rejected.append({"id": f"ch{cid}-m{message['id']}", "channelId": cid,
                                     "messageId": message["id"], "name": title,
                                     "channel": channel, "source": preview_link,
                                     "caption": caption, "reason": reason,
                                     "originalImageFilename": original, "imageSha256": digest,
                                     "scope": "exported_message", "visualReview": review})
                    continue
                if not asset:
                    unavailable += 1
                    missing_images += 1
                item = by_message_key.get((cid, message["id"]))
                if item is None and preview_link:
                    item = by_message.get(preview_link)
                if item is None and len(explicit) == 1 and explicit[0] not in conflicted_ids:
                    item = by_model_id.get(explicit[0])
                if item is None and len(source_model_ids) == 1:
                    item = by_scoped_source_id.get((cid, source_model_ids[0]))
                if item is None and digest:
                    candidate = by_hash.get(digest)
                    incoming_kind = review.get("assetType") or explicit_asset_kind(classification_title(title), caption)[0]
                    resource_kinds = {"course", "app", "plugin_script", "revit", "hdri", "material_texture"}
                    if candidate and (incoming_kind in resource_kinds or candidate.get("assetType") in resource_kinds) and incoming_kind != candidate.get("assetType"):
                        candidate = None  # A reused cover/render is not shared asset identity.
                    item = candidate
                if item is None:
                    ident = explicit[0] if len(explicit) == 1 and explicit[0] not in conflicted_ids else f"ch{cid}-m{message['id']}"
                    item = {"id": ident, "ref": f"CH{cid}-M{message['id']}",
                            "name": title or f"Unnamed model · {channel} · post {message['id']}",
                            "category": category_for(title, caption), "image": "",
                            "source": preview_link, "channel": channel, "archives": "",
                            "caption": caption, "tags": [tag for tag, regex in TAG_RULES if re.search(regex, caption, re.I)],
                            "date": message.get("date", ""),
                            "renderer": "Corona" if re.search("corona", caption, re.I) else "V-Ray" if re.search(r"v-?ray", caption, re.I) else "Not specified",
                            "sources": [], "modelIds": explicit, "imageHashes": []}
                    items.append(item)
                    imported_count += 1
                detected_type = asset_type(title or item.get("name", ""), caption)
                types = {item.get("type"), detected_type}
                item["type"] = "Full scene" if "Full scene" in types else "Individual model" if "Individual model" in types else "Unclassified"
                if item["type"] == "Full scene":
                    item["category"] = "Full scenes"
                apply_review(item, review or overrides.get(item["id"], item.get("visualReview", {})))
                image_name = preview_filename(output, digest or 'unavailable-' + str(cid) + '-' + str(message['id']), getattr(args, "preview_format", "webp"))
                if asset:
                    write_preview(asset, output / image_name)
                    # Replace an old preview only when it was unavailable.
                    if not item.get("image") or "/unavailable-" in item["image"]:
                        item["image"] = image_name
                        item["imageStatus"] = "retained"
                elif not item.get("image"):
                    # Neutral unavailable-media placeholder, never a substitute model rendering.
                    img = Image.new("RGB", (600, 600), "#f0eee8")
                    ImageDraw.Draw(img).text((40, 290), "Preview unavailable in export", fill="#64685e")
                    img.save(output / image_name)
                    item["image"] = image_name
                    item["imageStatus"] = "unavailable_in_export"
                if digest:
                    unique_append(item.setdefault("imageHashes", []), digest)
                    by_hash[digest] = item
                for ident in explicit:
                    unique_append(item.setdefault("modelIds", []), ident)
                for source_ident in source_model_ids:
                    unique_append(item.setdefault("sourceModelIds", []), source_ident)
                if len(explicit) == 1 and explicit[0] not in conflicted_ids:
                    by_model_id[explicit[0]] = item
                if len(source_model_ids) == 1:
                    by_scoped_source_id[(cid, source_model_ids[0])] = item

                links_in_preview = urls(message)
                related = []
                for archive in archives:
                    evidence = ""
                    if explicit and set(explicit) & set(archive["ids"]):
                        evidence = "matching_explicit_model_id"
                    elif source_model_ids and set(source_model_ids) & set(archive["sourceIds"]):
                        evidence = "matching_explicit_scoped_source_model_id"
                    elif archive["source"] and archive["source"] in links_in_preview:
                        evidence = "explicit_archive_post_link"
                    elif title and len(normalized_name(title)) >= 12 and photo_titles[normalized_name(title)] == 1 and normalized_name(title) == normalized_name(archive["filename"]):
                        evidence = "exact_unique_title_filename" if sum(normalized_name(a["filename"]) == normalized_name(title) for a in archives) == 1 else ""
                    if evidence:
                        related.append({"filename": archive["filename"], "source": archive["source"],
                                        "messageId": archive["messageId"], "associationEvidence": evidence})
                source_record = {"channelId": cid, "channel": channel, "messageId": message["id"],
                                 "source": preview_link, "previewLink": preview_link,
                                 "archiveLinks": related, "originalImageFilename": original,
                                 "image": image_name if asset else "", "imageSha256": digest,
                                 "caption": caption, "date": message.get("date", ""),
                                 "imageStatus": "retained" if asset else "unavailable_in_export",
                                 "linkStatus": "constructed_from_verified_channel" if preview_link else "channel_link_unavailable",
                                 "modelIdStatus": "provided" if explicit else "missing",
                                 "sourceModelIds": source_model_ids,
                                 "sourceModelIdScope": cid,
                                 "sourceModelIdsVerified": numeric_ids_allowed and bool(source_model_ids),
                                 "nameStatus": "missing" if name_missing else "caption_derived_unverified"}
                source_record["downloadStatus"] = "Archive linked" if related else "Source inquiry required" if re.search(r"\bcontact\b|\bdm\b|\binbox\b|message\s+us|\bbuy\b|\bpurchase\b", caption, re.I) else "Archive not verified"
                # Reimporting updates provenance rather than multiplying sources.
                item["sources"] = [s for s in item["sources"] if not (str(s.get("channelId", "")) == cid and s.get("messageId") == message["id"]) and not (preview_link and s.get("source") == preview_link)]
                item["sources"].append(source_record)
                verified_source_ids = {ident for source in item["sources"] if source.get("sourceModelIdsVerified") for ident in source.get("sourceModelIds", [])}
                item["sourceModelIdsVerified"] = bool(item.get("sourceModelIds")) and set(item["sourceModelIds"]).issubset(verified_source_ids)
                item["downloadStatus"] = "Archive linked" if any(s.get("archiveLinks") for s in item["sources"]) else "Source inquiry required" if any(s.get("downloadStatus") == "Source inquiry required" for s in item["sources"]) else "Archive not verified"
                if related:
                    old_names = [x for x in item.get("archives", "").split(" | ") if x]
                    for related_archive in related:
                        unique_append(old_names, related_archive["filename"])
                    item["archives"] = " | ".join(old_names)
                item["verification"] = "Source metadata retained; model name/category/usage rights not verified"
                item["nameStatus"] = "missing" if item["name"].startswith("Unnamed model ·") else "caption_derived_unverified"
                item["modelIdStatus"] = "provided" if item.get("modelIds") else "missing"
                if preview_link:
                    by_message[preview_link] = item
                by_message_key[(cid, message["id"])] = item
            # Keep the UI's discovered-by-name registry while replacing this channel's provisional row.
            for old_key in list(channel_rows):
                if old_key != cid and not channel_rows[old_key].get("id") and channel_rows[old_key].get("name") == channel:
                    del channel_rows[old_key]
            partial = bool(chat.get("_partial_export"))
            channel_rows[cid] = {"id": cid, "name": channel, "username": config.get("username", ""),
                                 "status": "Exporting — partial snapshot" if partial else "Imported snapshot",
                                 "fullHistory": bool(config.get("full_history")) and not partial,
                                 "partialSnapshot": partial, "snapshotSha256": chat.get("_snapshot_sha256", ""),
                                 "snapshotBytes": chat.get("_snapshot_bytes"),
                                 "exportMessageCount": len(messages), "previewCount": preview_count,
                                 "excludedNonassetPreviewCount": excluded_previews,
                                 "missingPreviewCount": unavailable, "importedAt": datetime.now(timezone.utc).isoformat(),
                                 "note": config.get("note", ""),
                                 "sourceLinksVerified": False}
    for cid, config in manifest.items():
        channel_rows.setdefault(cid, {"id": cid, "name": config.get("name", cid), "username": config.get("username", ""), "status": config.get("status", "pending_export"), "fullHistory": False, "note": config.get("note", "")})
    items = split_identity_conflicts(items, splits)
    for item in items:
        enrich_classification(item)
    # Preserve previous project fields while refreshing auditable counts.
    result = dict(prior)
    result.update(models=items, exportedImages=sum(int(c.get("previewCount", 0)) for c in channel_rows.values()),
                  channel="Multiple channels", exportDate=datetime.now(timezone.utc).date().isoformat())
    (output / "catalog.json").write_text(json.dumps(result, ensure_ascii=False, indent=2), "utf-8")
    coverage = {"updatedAt": datetime.now(timezone.utc).isoformat(), "channels": list(channel_rows.values()),
                "uniqueModels": len(items), "note": "Coverage refers to supplied exports, not a live Telegram sync. Source post availability and usage rights are unverified."}
    (output / "channels.json").write_text(json.dumps(coverage, ensure_ascii=False, indent=2), "utf-8")
    # Rejected course/ad metadata is not published as a website asset.
    audit_dir = output.parent / "import_audit" if output.name == "dist" else output / "audit"
    audit_dir.mkdir(exist_ok=True)
    unique_rejected = {}
    for rejection in rejected:
        key = (rejection.get("source") or rejection.get("id", ""), rejection["reason"])
        unique_rejected[key] = rejection
    (audit_dir / "excluded_items.json").write_text(json.dumps({"items": list(unique_rejected.values()), "note": "Excluded from model browsing only. Original Telegram exports and media have not been deleted."}, ensure_ascii=False, indent=2), "utf-8")
    return {"uniqueModels": len(items), "newModels": imported_count, "channels": len(channel_rows),
            "missingImages": missing_images, "skippedServicePhotos": skipped_services,
            "excludedAuditRecords": len(unique_rejected),
            "categories": dict(Counter(item["category"] for item in items)), "output": str(output)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("exports", nargs="+", help="Telegram Desktop export directories or result.json files")
    parser.add_argument("--manifest", required=True, help="Explicit channel id/verified username mapping")
    parser.add_argument("--existing", default=str(Path(__file__).parent / "dist" / "catalog.json"))
    parser.add_argument("--output-dir", default=str(Path(__file__).parent / "staging"))
    parser.add_argument("--allow-partial", action="store_true", help="Explicitly import complete messages from a still-running, truncated single-channel export; coverage remains partial")
    parser.add_argument("--overrides", help="Root-approved visual review JSON with models keyed by stable catalogue id")
    parser.add_argument("--preview-format", choices=("webp", "jpg"), default="webp", help="New thumbnail format; existing valid WebP/JPEG thumbnails are reused")
    args = parser.parse_args()
    print(json.dumps(import_catalog(args), ensure_ascii=True))


if __name__ == "__main__":
    main()
