// Static checks for the deployable website in dist/: relative routes (GitHub Pages subpath safe), referenced files
// present, local previews present, Fab links, and nothing private in the deployable folder.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const dist = path.resolve(__dirname, '..', 'dist');
const html = fs.readFileSync(path.join(dist, 'index.html'), 'utf8');

const refs = [...html.matchAll(/(?:src|href)="([^"#]+)"/g)].map(m => m[1]).filter(u => !/^https?:|^mailto:/.test(u));
for (const r of refs) {
  assert(!r.startsWith('/'), 'Root-absolute path breaks a GitHub Pages subpath: ' + r);
  const file = r.split('?')[0];
  if (file === './') continue;
  assert(fs.existsSync(path.join(dist, file)), 'Missing referenced file: ' + r);
}
for (const js of ['app.js', 'fab-resources.js']) {
  const src = fs.readFileSync(path.join(dist, js), 'utf8');
  for (const m of src.matchAll(/fetch\(\s*['"`]([^'"`]+)/g)) assert(!m[1].startsWith('/'), `${js}: root-absolute fetch ${m[1]}`);
}
assert(html.includes('href="https://www.fab.com/sellers/Quixel%20Megascans"'), 'Quixel Megascans seller link missing');
assert(html.includes('href="https://www.fab.com/sellers/Quixel%20Megascans?is_free=1"'), 'Browse free Megascans link missing');
assert(html.includes('narrative-models-logo.svg') && html.includes('rel="icon" href="narrative-models-mark.svg"'), 'Brand assets missing');

const catalog = JSON.parse(fs.readFileSync(path.join(dist, 'catalog.json')));
let images = 0;
for (const m of catalog.models) for (const img of [m.image, ...(m.sources || []).map(s => s.image)].filter(Boolean)) {
  if (!img.startsWith('images/')) continue;
  images++;
  assert(fs.existsSync(path.join(dist, img)), 'Missing local preview ' + img + ' for ' + m.id);
}

const forbidden = /(\.session(-journal)?$|\.env$|telegram-collector|\.upload-hold|import_audit|reviewed_overrides|source_media|\.py$|\.pyc$|result\.json$|password|secret)/i;
const walk = d => fs.readdirSync(d, { withFileTypes: true }).flatMap(e => e.isDirectory() ? walk(path.join(d, e.name)) : [path.join(d, e.name)]);
const files = walk(dist);
for (const f of files) assert(!forbidden.test(path.relative(dist, f)), 'Private or authoring file in deployable folder: ' + path.relative(dist, f));
for (const f of files.filter(f => /\.(js|html|json)$/.test(f) && fs.statSync(f).size < 2e6)) {
  const t = fs.readFileSync(f, 'utf8');
  assert(!/api_hash|api_id\s*[:=]\s*\d|BEGIN (RSA|OPENSSH) PRIVATE KEY|ghp_[A-Za-z0-9]{20}/.test(t), 'Credential-like content in ' + path.relative(dist, f));
}
console.log(JSON.stringify({ status: 'passed', referencedFiles: refs.length, localPreviewsChecked: images, deployableFiles: files.length }));
