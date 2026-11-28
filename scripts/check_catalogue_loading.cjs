const zlib=require('node:zlib');function readJson(p){const b=fs.readFileSync(p);return JSON.parse(p.endsWith('.gz')?zlib.gunzipSync(b):b)};
const fs=require('node:fs'),path=require('node:path'),vm=require('node:vm'),assert=require('node:assert/strict');
const root=path.resolve(__dirname,'..'),dist=path.join(root,'dist'),nodes=new Map(),state=new Map();
const base=JSON.parse(fs.readFileSync(path.join(dist,'catalog.json'))), retained=base.models[0].id;
state.set('narrative-studio-state-v2',JSON.stringify({favourites:[retained],projects:[{id:'qa-project',name:'Existing project',items:{[retained]:{quantity:3,status:'Approved',notes:'Keep my correction'}}}],activeProjectId:'qa-project'}));
function node(s){if(!nodes.has(s))nodes.set(s,{hidden:false,dataset:{},classList:{add(){},remove(){},toggle(){}},setAttribute(){},insertAdjacentHTML(_p,h){this.innerHTML=(this.innerHTML||'')+h;},innerHTML:'',textContent:''});return nodes.get(s);}
const context={console,URL,Blob,Response,TextDecoder,DecompressionStream,setTimeout,clearTimeout,localStorage:{getItem:k=>state.get(k)||null,setItem:(k,v)=>state.set(k,v)},document:{querySelector:node,querySelectorAll:()=>[]},fetch:async p=>({ok:fs.existsSync(path.join(dist,p)),json:async()=>readJson(path.join(dist,p)),arrayBuffer:async()=>{const b=fs.readFileSync(path.join(dist,p));return b.buffer.slice(b.byteOffset,b.byteOffset+b.byteLength)}})};
vm.createContext(context);let js=fs.readFileSync(path.join(dist,'app.js'),'utf8').replace('bind();renderSections();counters();','');js=js.slice(0,js.indexOf('loadCatalogue().catch'));
vm.runInContext(js+';globalThis.qa={loadCatalogue,count:(q,s)=>{filters.query=q;section=s;return filtered().length},categories:s=>{section=s;populateCategories()},asset:id=>byId.get(id),project,favourites};',context);

async function run() {
 const start=Date.now(), qa=context.qa;
 const manifest=readJson(path.join(dist,'shared-library/manifest.json'));
 await qa.loadCatalogue();
 assert.equal(node('#totalCount').textContent,(base.models.length+manifest.importedRecords).toLocaleString());
 assert(!node('#scopeNote').textContent.includes('incomplete'));
 assert(qa.asset(retained));assert(qa.favourites.has(retained));
 assert.equal(qa.project().items[retained].quantity,3);
 assert.equal(qa.project().items[retained].notes,'Keep my correction');
 assert.equal(qa.asset('shared-1375941084-715')._section,'plugin_script');
 assert.equal(qa.asset('shared-1495206648-2436')._section,'hdri');
 assert.equal(qa.asset('shared-1375941084-722')._section,'course');
 assert.equal(qa.asset('shared-1811887579-190834')._cat,'Play & sports');
 assert.equal(qa.asset('shared-1873350519-44'),undefined);
 assert.equal(qa.asset('shared-1647260698-56154')._section,'material_texture');
 assert.equal(qa.asset('shared-1811887579-119453')._section,'material_texture');
 assert.equal(qa.asset('shared-1495206648-8362')._section,'model');
 assert.equal(qa.asset('102801.5391d33788417')._review,'reviewed');
 assert.equal(qa.asset('102801.5391d33788417')._cat,'Appliances & Electronics');
 qa.categories('course');
 assert(node('#category').innerHTML.includes('Courses'));
 assert(!node('#category').innerHTML.includes('Sofas'));
 qa.categories('model');
 assert(!node('#category').innerHTML.includes('Courses'));
 assert(node('#category').innerHTML.includes('Chairs &amp; Stools'));
 const desks=qa.count('white desk','model'),courses=qa.count('','course'),plugins=qa.count('','plugin_script');
 assert(desks>0);
 assert.equal(courses,manifest.countsByType.course+base.models.filter(x=>x.assetType==='course').length);
 assert.equal(plugins,manifest.countsByType.plugin_script+base.models.filter(x=>x.assetType==='plugin_script').length);
 assert(node('#grid').innerHTML.includes('Open source post'));
 console.log(JSON.stringify({status:'passed',count:node('#totalCount').textContent,deskSearch:desks,courses,plugins,retainedSelections:true,loadMs:Date.now()-start}));
}
run().catch(e=>{console.error(e);process.exitCode=1;});
