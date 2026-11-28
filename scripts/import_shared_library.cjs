// Import a user-authorized snapshot. Credentials never enter the source tree.
const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto'),zlib=require('node:zlib');
const root=path.resolve(__dirname,'..'), input=process.argv[2];
if(!input)throw Error('Supply the decoded snapshot path');
const {classify}=require('./shared_taxonomy.cjs');
const raw=fs.readFileSync(input), lib=JSON.parse(raw), current=JSON.parse(fs.readFileSync(path.join(root,'dist/catalog.json')));
const out=path.join(root,'dist/shared-library');fs.mkdirSync(out,{recursive:true});
const snapshotSha256=crypto.createHash('sha256').update(raw).digest('hex');
const previousPath=path.join(out,'manifest.json');
const previous=fs.existsSync(previousPath)?JSON.parse(fs.readFileSync(previousPath)):{};
const now=previous.snapshotSha256===snapshotSha256?previous.importedAt:new Date().toISOString(),origin='https://i7amood1997-arch.github.io/Telegram-library/';
const names=new Map(lib.channels.map(c=>[String(c.id),c.title]));
const getIds=x=>[...new Set((JSON.stringify({caption:x.cap,files:x.f}).match(/\b\d{5,10}\.[a-f0-9]{8,20}\b/gi)||[]).map(s=>s.toLowerCase()))];
const existingIds=new Map(),existingLinks=new Set();
for(const m of current.models){for(const id of m.modelIds||[]){if(!existingIds.has(id.toLowerCase()))existingIds.set(id.toLowerCase(),[]);existingIds.get(id.toLowerCase()).push(m.id);}for(const s of m.sources||[])existingLinks.add(s.source);}
const rows=lib.items.map(x=>{const row={...x,claimedIds:getIds(x)};row.classification=classify(row);return row;}),claims=new Map();
for(const x of rows)for(const id of x.claimedIds){if(!claims.has(id))claims.set(id,[]);claims.get(id).push(x);}
// A material versus object or scene claim is incompatible. Minor taxonomy
// differences (chair versus armchair) are retained as review candidates.
const family=x=>x.g==='Resources'?x.c:x.g==='Scenes'?'Scene':'Model';
const conflictingIds=new Set([...claims].filter(([,a])=>new Set(a.map(family)).size>1 || new Set(a.map(x=>x.classification.type).filter(Boolean)).size>1).map(([id])=>id));
const quarantine=[],excluded=[],kept=[],seen=new Set(),seenLinks=new Set(),sourceCounts={},taxonomyCorrections=[];
for(const x of rows){
  if(x.classification.exclude){excluded.push({id:x.id,source:x.l,reason:x.classification.exclude});continue;}
  if(seen.has(x.id)||existingLinks.has(x.l)||seenLinks.has(x.l)){excluded.push({id:x.id,source:x.l,reason:'Exact source record already present'});continue;}seen.add(x.id);seenLinks.add(x.l);
  const collisions=x.claimedIds.filter(id=>existingIds.has(id));
  if(collisions.length||x.claimedIds.some(id=>conflictingIds.has(id))){quarantine.push({id:x.id,source:x.l,claimedModelIds:x.claimedIds,existingIds:[...new Set(collisions.flatMap(id=>existingIds.get(id)))],reason:collisions.length?'Claimed ID already in reviewed catalogue; no automatic merge':'Same claimed ID used for incompatible asset types',record:x});continue;}
  const {type,category,reason}=x.classification;
  if(reason)taxonomyCorrections.push({id:x.id,source:x.l,from:x.c,to:category,reason});
  const detailFile='details-'+String(Math.floor(kept.length/1000)).padStart(3,'0')+'.json.gz';
  const tags=[...new Set([...(x.tg||[]),...(x.m||[]),...(x.co||[]),x.s].filter(Boolean))];
  const record={id:'shared-'+x.id.replace(':','-'),name:x.t||'Unnamed source asset',assetType:type,category,classificationReason:reason,channel:names.get(String(x.ch))||String(x.ch),channelId:String(x.ch),source:x.l,image:x.th?origin+'thumbs/'+encodeURIComponent(x.th):'',date:new Date(x.d*1000).toISOString(),renderer:x.r==='Unknown'?'Not specified':x.r,tags,modelIds:x.claimedIds,reviewStatus:'source_classified',externalSnapshot:true,externalDetail:'shared-library/'+detailFile,searchText:[x.cap,...(x.f||[]).map(f=>f[0])].filter(Boolean).join(' ')};
  kept.push({index:record,detail:{...x,claimedIds:undefined,classification:undefined}});sourceCounts[x.ch]=(sourceCounts[x.ch]||0)+1;
}
const files=[],details=[],types=Object.keys(Object.fromEntries(kept.map(x=>[x.index.assetType,1]))),categories=[...new Set(kept.map(x=>x.index.category))],renderers=[...new Set(kept.map(x=>x.index.renderer))];
for(let i=0;i<kept.length;i+=1000){const file='details-'+String(Math.floor(i/1000)).padStart(3,'0')+'.json.gz';fs.writeFileSync(path.join(out,file),zlib.gzipSync(JSON.stringify(kept.slice(i,i+1000).map(x=>x.detail))));details.push(file);}
for(let i=0;i<kept.length;i+=2500){const file='index-'+String(Math.floor(i/2500)).padStart(3,'0')+'.json.gz';fs.writeFileSync(path.join(out,file),zlib.gzipSync(JSON.stringify(kept.slice(i,i+2500).map(({index:x,detail:d})=>[d.id,x.name,types.indexOf(x.assetType),categories.indexOf(x.category),lib.channels.findIndex(c=>String(c.id)===String(d.ch)),x.source,d.th||'',d.d,renderers.indexOf(x.renderer),x.tags,x.modelIds,Number(x.externalDetail.match(/details-(\d+)/)[1]),x.searchText,...(x.classificationReason?[x.classificationReason]:[])]))));files.push(file);}
const summary={schemaVersion:1,origin,importedAt:now,sourceUpdatedAt:new Date(lib.updated_at*1000).toISOString(),snapshotSha256,taxonomyCorrections:taxonomyCorrections.length,sourceRecords:lib.items.length,importedRecords:kept.length,quarantinedRecords:quarantine.length,excludedRecords:excluded.length,indexFiles:files,detailFiles:details,previews:'Remote source URLs, loaded on demand; not mirrored',archiveFilesDownloaded:0,uniqueModelsVerified:false,classification:'Source categories with documented metadata corrections; shared previews not individually reviewed',totalCatalogueRecords:current.models.length+kept.length,sourceCounts,countsByType:{}};
summary.indexEncoding='tuple-v1';summary.dictionaries={types,categories,renderers,channels:lib.channels};
for(const x of kept)summary.countsByType[x.index.assetType]=(summary.countsByType[x.index.assetType]||0)+1;
fs.writeFileSync(path.join(out,'manifest.json'),JSON.stringify(summary));
fs.mkdirSync(path.join(root,'import_audit'),{recursive:true});
fs.writeFileSync(path.join(root,'import_audit/shared-library-20261126.json'),JSON.stringify({...summary,quarantine,excluded,classificationChanges:taxonomyCorrections}));
const coverage=JSON.parse(fs.readFileSync(path.join(root,'dist/channels.json')));
for(const c of lib.channels){let entry=coverage.channels.find(r=>String(r.id)===String(c.id));if(!entry){entry={id:String(c.id),name:c.title};coverage.channels.push(entry);}entry.sharedSnapshot={importedAt:now,sourceUpdatedAt:summary.sourceUpdatedAt,indexedRecordCount:sourceCounts[c.id]||0,origin,fullHistory:false};entry.notes=[(entry.notes||entry.note||'').replace(/\s*\d+ additional shared-library records imported\.[\s\S]*/,''),`${sourceCounts[c.id]||0} additional shared-library records imported. Source metadata and thumbnail URLs retained; channel completeness and post availability not verified.`].filter(Boolean).join(' ');if(!entry.status||entry.status==='Pending import')entry.status='Imported shared snapshot';}
coverage.updatedAt=new Date().toISOString();coverage.recordCount=summary.totalCatalogueRecords;coverage.note ||= 'Supplied export and shared-library snapshots. Not a live Telegram or account-wide sync. Remote previews depend on the original host.';
fs.writeFileSync(path.join(root,'dist/channels.json'),JSON.stringify(coverage,null,2));
console.log(JSON.stringify(summary,null,2));
