const zlib=require('node:zlib');function readJson(p){const b=fs.readFileSync(p);return JSON.parse(p.endsWith('.gz')?zlib.gunzipSync(b):b)};
const fs=require('node:fs'),path=require('node:path'),vm=require('node:vm'),assert=require('node:assert/strict');
const root=path.resolve(__dirname,'..'),dist=path.join(root,'dist'),manifest=JSON.parse(fs.readFileSync(path.join(dist,'shared-library/manifest.json')));
let js=fs.readFileSync(path.join(dist,'app.js'),'utf8');
js=js.replace('bind();renderSections();counters();','');js=js.slice(0,js.indexOf('loadCatalogue().catch'));
const context={console,URL,Blob,Response,TextDecoder,DecompressionStream,localStorage:{getItem:()=>null},document:{querySelector:()=>null},setTimeout,clearTimeout,fetch:async p=>({ok:true,json:async()=>readJson(path.join(dist,p)),arrayBuffer:async()=>{const b=fs.readFileSync(path.join(dist,p));return b.buffer.slice(b.byteOffset,b.byteOffset+b.byteLength)}})};
vm.createContext(context);vm.runInContext(js+';globalThis.qa={normalizeAsset,expandShared,sourcesFor,actualModelId,loadSharedDetails,renderCard,image};',context);
const qa=context.qa,base=JSON.parse(fs.readFileSync(path.join(dist,'catalog.json'))),ids=new Set(base.models.map(x=>x.id)),detailCache=new Map();let count=0,resources=0;
const start=Date.now();
for(const file of manifest.indexFiles){assert(fs.statSync(path.join(dist,'shared-library',file)).size<25*1024*1024);for(const row of readJson(path.join(dist,'shared-library',file))){
 const raw=qa.expandShared(row,manifest),x=qa.normalizeAsset(raw);assert(!ids.has(x.id),'Duplicate stable ID');ids.add(x.id);assert.equal(x._review,'source_classified');assert.equal(x._sources[0].kind,'shared_snapshot');assert.equal(x._sources[0].archiveLinks.length,0,'Unverified archive association');assert.equal(x.source,row[5]);if(row[6])assert(x.image.startsWith(manifest.origin+'thumbs/'));assert(x._search.includes(x.name.toLowerCase().normalize('NFKD').replace(/[\u0300-\u036f\u064b-\u065f]/g,''))||x._search.length>0);if(['app','course','plugin_script'].includes(x._type))resources++;
 const part=raw.externalDetail;if(!detailCache.has(part))detailCache.set(part,new Set(readJson(path.join(dist,part)).map(d=>'shared-'+d.id.replace(':','-'))));assert(detailCache.get(part).has(x.id),'Wrong detail shard');
 if(count===0){assert(qa.renderCard(x).includes('Open source post'));globalThis.first=x;}
 count++;
}}
assert.equal(count,manifest.importedRecords);assert.equal(ids.size,manifest.totalCatalogueRecords);assert.equal(manifest.sourceRecords,manifest.importedRecords+manifest.quarantinedRecords+manifest.excludedRecords);assert.equal(qa.image('https://evil.example/a.webp'),'');assert.equal(qa.image('../secret.webp'),'');
qa.loadSharedDetails(globalThis.first).then(()=>{assert(globalThis.first._detailLoaded);assert(globalThis.first.caption);assert(!globalThis.first.archives.includes('undefined'));console.log(JSON.stringify({status:'passed',newRecords:count,total:ids.size,resourceRecords:resources,checkedDetails:detailCache.size,runtimeMs:Date.now()-start}));}).catch(e=>{console.error(e);process.exitCode=1;});
