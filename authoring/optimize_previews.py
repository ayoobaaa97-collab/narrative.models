"""Compress generated website thumbnails; Telegram original photos are untouched."""
import json
from pathlib import Path
from PIL import Image, ImageOps

root = Path(__file__).resolve().parent / 'dist'
catalog_path = root / 'catalog.json'
catalog = json.loads(catalog_path.read_text('utf-8'))
references = set()

def collect(value):
    if isinstance(value, dict):
        for child in value.values(): collect(child)
    elif isinstance(value, list):
        for child in value: collect(child)
    elif isinstance(value, str) and value.startswith('images/'):
        references.add(value)

collect(catalog)
mapping = {}
before = 0
after = 0
for relative in sorted(references):
    source = (root / relative).resolve()
    if source.parent != (root / 'images').resolve():
        raise ValueError('Unexpected image path')
    before += source.stat().st_size
    destination = source.with_suffix('.webp')
    if source.suffix.lower() != '.webp':
        with Image.open(source) as image:
            image = ImageOps.exif_transpose(image).convert('RGB')
            image.thumbnail((600, 600))
            image.save(destination, 'WEBP', quality=80, method=4)
        with Image.open(destination) as image: image.verify()
    mapping[relative] = destination.relative_to(root).as_posix()
    after += destination.stat().st_size

def rewrite(value):
    if isinstance(value, dict): return {key: rewrite(child) for key, child in value.items()}
    if isinstance(value, list): return [rewrite(child) for child in value]
    return mapping.get(value, value) if isinstance(value, str) else value

catalog_path.write_text(json.dumps(rewrite(catalog), ensure_ascii=False), 'utf-8')
used = set(mapping.values())
# Only generated, unreferenced website thumbnails are removed. No recursion.
removed = 0
for path in (root / 'images').iterdir():
    if path.is_file() and path.suffix.lower() in {'.jpg', '.jpeg', '.webp'}:
        if path.relative_to(root).as_posix() not in used:
            path.unlink()
            removed += 1
print(json.dumps({'images': len(mapping), 'before_bytes': before, 'after_bytes': after,
                  'unused_generated_thumbnails_removed': removed}))
