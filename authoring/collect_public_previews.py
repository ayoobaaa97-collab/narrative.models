"""Collect public Telegram preview photos only; never download model archives.
Output is a review staging directory, not a production catalogue. Every photo needs visual review.
"""
import argparse, concurrent.futures, datetime, hashlib, io, json, re, urllib.parse, urllib.request
from html.parser import HTMLParser
from pathlib import Path
from PIL import Image

class Node:
    def __init__(self, tag='root', attrs=()): self.tag=tag; self.attrs=dict(attrs); self.children=[]
    def text(self): return ''.join(c.text() if isinstance(c,Node) else c for c in self.children)
    def find(self, cls):
        result=[self] if cls in self.attrs.get('class','').split() else []
        for c in self.children:
            if isinstance(c,Node): result.extend(c.find(cls))
        return result
    def tags(self, tag):
        result=[self] if self.tag==tag else []
        for c in self.children:
            if isinstance(c,Node): result.extend(c.tags(tag))
        return result
class Parser(HTMLParser):
    def __init__(self): super().__init__(); self.root=Node(); self.stack=[self.root]
    def handle_starttag(self,t,a):
        n=Node(t,a); self.stack[-1].children.append(n)
        if t=='br': n.children.append('\n')
        if t not in {'area','base','br','col','embed','hr','img','input','link','meta','param','source','track','wbr'}: self.stack.append(n)
    def handle_endtag(self,t):
        for i in range(len(self.stack)-1,0,-1):
            if self.stack[i].tag==t: self.stack=self.stack[:i]; break
    def handle_data(self,d): self.stack[-1].children.append(d)
def fetch(url):
    return urllib.request.urlopen(urllib.request.Request(url,headers={'User-Agent':'Mozilla/5.0'}),timeout=30).read()
def norm(s): return ''.join(c.casefold() for c in s if c.isalnum())
def title(caption, username):
    lines=[s.strip() for s in caption.splitlines() if s.strip()]
    if username.lower()=='free3dinteriorpublic':
        for i,s in enumerate(lines):
            if '|' in s and any(x in s.lower() for x in ('corona','vray','v-ray')) and i+1<len(lines): return lines[i+1]
    return lines[0] if lines else ''
def parse(html, page):
    p=Parser(); p.feed(html); posts=[]
    for n in p.root.find('tgme_widget_message'):
        data=n.attrs.get('data-post','')
        if not re.fullmatch(r'[A-Za-z0-9_]+/\d+',data): continue
        username,mid=data.split('/'); cap=n.find('tgme_widget_message_text'); docs=n.find('tgme_widget_message_document_title'); photos=n.find('tgme_widget_message_photo_wrap'); dates=n.tags('time')
        rec={'channelUsername':username,'messageId':int(mid),'telegramSourceLink':'https://t.me/'+data,'caption':cap[0].text().strip() if cap else '', 'date':dates[0].attrs.get('datetime') if dates else None,'sourcePage':page}
        rec['title']=title(rec['caption'],username)
        if docs: rec['filename']=docs[0].text().strip()
        if photos:
            match=re.search(r'background-image\s*:\s*url\([\x27\"]?([^\x27\")]+)',photos[0].attrs.get('style',''))
            if match: rec['imageUrl']=match.group(1)
        posts.append(rec)
    links=p.root.find('tme_messages_more')
    previous=next((urllib.parse.urljoin(page,x.attrs.get('href','')) for x in links if 'before=' in x.attrs.get('href','')),None)
    return posts, previous

def main():
    ap=argparse.ArgumentParser(description=__doc__); ap.add_argument('--output',required=True); ap.add_argument('--channels',nargs='+',default=['Free3Dinteriorpublic','Textures_Album','REvit_LIbrary']); ap.add_argument('--pages',type=int,default=1); ap.add_argument('--query',help='Optional public channel search, e.g. #script'); ap.add_argument('--catalog'); ap.add_argument('--reuse-html',action='store_true'); a=ap.parse_args()
    out=Path(a.output).resolve()
    if any(s.lower()=='dist' for s in out.parts): raise SystemExit('Stage outside dist.')
    out.mkdir(parents=True,exist_ok=True); (out/'images').mkdir(exist_ok=True)
    now=datetime.datetime.now(datetime.timezone.utc).isoformat(); allposts=[]; audit=[]
    for ch in a.channels:
        if not re.fullmatch(r'[A-Za-z0-9_]+',ch): raise SystemExit('Invalid username')
        page='https://t.me/s/'+ch
        if a.query: page+='?'+urllib.parse.urlencode({'q':a.query})
        for index in range(max(1,min(a.pages,5))):
            htmlpath=out/(ch+('' if index==0 else '_previous' if index==1 else '_page'+str(index+1))+'.html')
            try:
                raw=htmlpath.read_bytes() if a.reuse_html and htmlpath.exists() else fetch(page)
                htmlpath.write_bytes(raw); posts,previous=parse(raw.decode('utf-8'),page); allposts.extend(posts)
                audit.append({'url':page,'htmlPath':str(htmlpath),'postCount':len(posts),'checkedAt':now})
                if not previous: break
                page=previous
            except Exception as e: audit.append({'url':page,'error':str(e)}); break
    dedup={p['telegramSourceLink']:p for p in allposts}; allposts=list(dedup.values()); files=[p for p in allposts if p.get('filename') and not p['filename'].lower().endswith(('.exe','.msi','.bat','.cmd'))]
    items=[]
    for p in allposts:
        if not p.get('imageUrl'): continue
        p.update({'channelName':p['channelUsername'],'sourcePageChecked':True,'checkedAt':now,'archiveLinks':[], 'visualReview':{'status':'pending'}})
        for f in files:
            if f['channelUsername'].lower()!=p['channelUsername'].lower(): continue
            t=norm(p['title']); ft=norm(f['title']); fn=norm(Path(f['filename']).stem); evidence=None
            if t and len(t)>=8 and t==ft: evidence='Exact repeated caption title on photo and attachment post'
            elif t and len(t)>=8 and fn.startswith(t): evidence='Full caption title matches attachment filename after removing separators'
            else:
                code=re.match(r'[A-Za-z]+\d+[A-Za-z]*',p['title'])
                if code and len(code.group())>=7 and fn.startswith(norm(code.group())): evidence='Exact specific alphanumeric material code in caption and filename: '+code.group()
            if evidence: p['archiveLinks'].append({'source':f['telegramSourceLink'],'messageId':f['messageId'],'filename':f['filename'],'associationEvidence':evidence,'downloadStatus':'not_downloaded','contentsVerified':False})
        items.append(p)
    def download(p):
        try:
            u=urllib.parse.urlparse(p['imageUrl'])
            if u.scheme!='https' or not (u.hostname.endswith('.telesco.pe') or u.hostname.endswith('.telegram.org') or u.hostname.endswith('.t.me')): raise ValueError('Unrecognized public preview host')
            path=out/'images'/(p['channelUsername']+'_'+str(p['messageId'])+'.jpg')
            raw=path.read_bytes() if a.reuse_html and path.exists() else fetch(p['imageUrl'])
            im=Image.open(io.BytesIO(raw)); im.verify(); path.write_bytes(raw)
            p.update({'imagePath':str(path),'imageSha256':hashlib.sha256(raw).hexdigest(),'imageBytes':len(raw)})
        except Exception as e: p['downloadError']=str(e)
        return p
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool: items=list(pool.map(download,items))
    if a.catalog:
        cat=json.loads(Path(a.catalog).read_text(encoding='utf-8')); models=cat.get('models',[]) if isinstance(cat,dict) else cat
        for p in items:
            ids=set(re.findall(r'\d{5,10}\.[a-fA-F0-9]{8,20}',p['caption']+' '+ ' '.join(x['filename'] for x in p['archiveLinks'])))
            p['modelIds']=sorted(ids); candidates=[]
            for m in models:
                hashes=set(m.get('imageHashes',[])); hashes.update(s.get('imageSha256','') for s in m.get('sources',[]))
                matchids=ids.intersection(m.get('modelIds',[]))
                if (p.get('imageSha256') in hashes) or matchids: candidates.append({'catalogId':m['id'],'exactImageHash':p.get('imageSha256') in hashes,'sharedModelIds':sorted(matchids),'action':'review_only_no_merge'})
            p['duplicateCandidates']=candidates
    result={'schemaVersion':1,'checkedAt':now,'scope':'Bounded public preview pages; not complete channel history. Archive contents and access rights not verified.','archiveDownloads':0,'items':items,'fetchAudit':audit}
    (out/'batch.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps({'items':len(items),'downloaded':sum('imagePath' in p for p in items),'manifest':str(out/'batch.json')}))
if __name__=='__main__': main()
