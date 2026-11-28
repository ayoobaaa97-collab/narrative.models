import json,re
from pathlib import Path
from PIL import Image,ImageOps
root=Path(__file__).resolve().parent
source=root.parents[1]/'output'/'Telegram_Model_Library'
records=json.loads((source/'Model_Image_Database.json').read_text('utf-8'))
out=root/'dist'; (out/'images').mkdir(exist_ok=True)
items=[]; ids=set()
def classify(title, caption):
    rules = [
        ('Decor', r'\b(tableware|sculpture|candlestick|vase|decorative|decor|mirror|rug|carpet|curtain|candle)\b'),
        ('Sofas', r'sofa|sectional|dambodue'),
        ('Beds', r'\bbed\b|headboard'),
        ('Chairs', r'chair|stool|pouf|ottoman|\bbench\b'),
        ('Storage', r'wardrobe|cabinet|shelving|shelf|shelves|dresser|\bconsole\b'),
        ('Tables', r'\btable\b|\bdesk\b'),
        ('Lighting', r'lamp|light|pendant|chandelier|sconce'),
        ('Plants', r'plant|flower|olive|bouquet|\btree\b|\btree\d+')]
    for text in [title, caption]:
        for category, pattern in rules:
            if re.search(pattern, text, re.I): return category
    return 'Other'
for r in records:
    modelid=r['Model IDs'].split(' | ')[0]
    if not modelid or modelid in ids:continue
    if re.search(r'training|course|tutorial',r['Model Name'],re.I):continue
    ids.add(modelid)
    lines=[x.strip() for x in r['Caption'].splitlines() if x.strip() and not x.lstrip().startswith('#')]
    clean=[]
    for line in lines:
        line=re.sub(r'\b\d{5,9}\.[a-fA-F0-9]{8,16}\b|https?://\S+|#\S+','',line)
        line=''.join(c for c in line if c.isalnum() or c in " -&.,()'/+")
        line=re.sub(r'\s+',' ',line).strip(' -.,')
        if line:clean.append(line)
    title=clean[0] if clean else 'Model '+modelid
    if len(title)>110:title=title[:107]+'...'
    imagefile='images/'+modelid+'.jpg'
    with Image.open(source/r['Image']) as img:
        img=ImageOps.exif_transpose(img).convert('RGB'); img.thumbnail((760,760))
        img.save(out/imagefile,'JPEG',quality=86,optimize=True)
    t=r['Caption']; tags=[]
    for tag,pat in [('Wood',r'wood|timber|oak|walnut'),('Fabric',r'fabric|boucle|upholster'),('Stone',r'marble|stone|travertine'),('Metal',r'metal|steel|brass'),('Leather',r'leather'),('Modern',r'modern'),('Minimal',r'minimal'),('Outdoor',r'outdoor')]:
        if re.search(pat,t,re.I):tags.append(tag)
    items.append(dict(id=modelid,ref=r['Reference'],name=title,category=classify(title,t),image=imagefile,source=r['Telegram Post'],channel=r['Channel'],archives=r['Archive Names'],caption=t,tags=tags,date=r['Date'],renderer='Corona' if re.search(r'corona',t,re.I) else 'V-Ray' if re.search(r'v-?ray',t,re.I) else 'Not specified'))
(out/'catalog.json').write_text(json.dumps(dict(models=items,exportedImages=len(records),channel='Nook Studio',exportDate='2026-11-11'),ensure_ascii=False),'utf-8')
print(json.dumps({'models':len(items),'categories':{c:sum(x['category']==c for x in items) for c in sorted(set(x['category'] for x in items))}}))
