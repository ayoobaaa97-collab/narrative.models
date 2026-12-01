'use strict';
// Lists every browseable record that has a preview image, using the deployed app.js loader itself, so the ids and
// image paths are exactly what the website uses. Output: JSON lines [id, image, section] for build_visual_index.py.
//   node scripts/list_visual_images.cjs > visual-list.jsonl
const fs = require('node:fs'), path = require('node:path'), vm = require('node:vm');
const check = fs.readFileSync(path.join(__dirname, 'check_catalogue_loading.cjs'), 'utf8');
// Reuse the browser stubs from the catalogue check (everything before its test body).
const setup = check.slice(0, check.indexOf('async function run()')) + ';globalThis.__visual={context,vm};';
new Function('require', '__dirname', setup)(require, __dirname);
const { context } = globalThis.__visual;
(async () => {
  await context.qa.loadCatalogue();
  const rows = vm.runInContext('data.filter(x=>image(x.image)).map(x=>[x.id,image(x.image),x._section])', context);
  process.stdout.write(rows.map(r => JSON.stringify(r)).join('\n') + '\n');
  console.error(rows.length + ' records with a preview image');
})().catch(e => { console.error(e); process.exitCode = 1; });
