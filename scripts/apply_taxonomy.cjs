#!/usr/bin/env node
'use strict';
/*
  Applies category tree v2 to every published record, append-only:
    - catalog.json: each record gains  tree: { group, sub, evidence, version }  (original category/taxonomy untouched)
    - shared-library index tuples: field 13 (classification reason) is kept/padded with null, field 14 = tree node index,
      field 15 = evidence index. Older readers ignore the extra fields.
    - shared-library/manifest.json: dictionaries.tree, dictionaries.treeEvidence, treeOrder, treeVersion, treeCounts.
  Writes docs/taxonomy-report.md. Re-running is idempotent (fields 14/15 are recomputed, not appended again).
  Usage: node scripts/apply_taxonomy.cjs [--dry-run]
*/
const fs = require('node:fs');
const path = require('node:path');
const zlib = require('node:zlib');
const { VERSION, classifyTree, treeOrder } = require('./taxonomy_v2.cjs');

const root = path.resolve(__dirname, '..');
const dist = path.join(root, 'dist');
const dry = process.argv.includes('--dry-run');
const gz = p => JSON.parse(zlib.gunzipSync(fs.readFileSync(p)));
const writeGz = (p, v) => fs.writeFileSync(p, zlib.gzipSync(Buffer.from(JSON.stringify(v)), { level: 9 }));

const TYPE_KEYS = { 'Individual model': 'model', 'Model collection': 'collection', 'Full scene': 'scene', 'Material / Texture': 'material_texture' };
function sectionOf(assetType, type, collection) {
  const k = String(assetType || '').toLowerCase().replace(/ /g, '_');
  if (['model', 'collection', 'scene', 'material_texture', 'hdri', 'revit', 'app', 'course', 'plugin_script', 'unknown'].includes(k)) return collection && k === 'model' ? 'model' : k;
  const s = String(assetType || type || 'Individual model').toLowerCase();
  if (/full.?scene|complete.?scene|^scenes?$/.test(s)) return 'scene';
  if (/hdri/.test(s)) return 'hdri'; if (/revit/.test(s)) return 'revit'; if (/material|texture/.test(s)) return 'material_texture';
  if (/plugin|script/.test(s)) return 'plugin_script'; if (/course|tutorial/.test(s)) return 'course';
  if (/useful app|software|application|^app$/.test(s)) return 'app'; if (/unclassified|unknown|unverified/.test(s)) return 'unknown';
  return 'model';
}

const nodes = new Map(), nodeList = [], evidence = new Map(), evidenceList = [];
const nodeIndex = (g, s) => { const k = g + '\u001f' + s; if (!nodes.has(k)) { nodes.set(k, nodeList.length); nodeList.push([g, s]); } return nodes.get(k); };
const evIndex = e => { if (!evidence.has(e)) { evidence.set(e, evidenceList.length); evidenceList.push(e); } return evidence.get(e); };
const counts = {}, bySource = { keyword: 0, fallback: 0 }, examples = {};
function tally(section, t, name) {
  const k = `${section}\u001f${t.group}\u001f${t.sub}`;
  counts[k] = (counts[k] || 0) + 1;
  bySource[/no keyword match/.test(t.evidence) ? 'fallback' : 'keyword']++;
  (examples[k] = examples[k] || []).length < 3 && name && !/^\d{5,}/.test(name) && examples[k].push(name);
}

// Base catalogue
const catalogPath = path.join(dist, 'catalog.json');
const catalog = JSON.parse(fs.readFileSync(catalogPath, 'utf8'));
for (const x of catalog.models) {
  const section = sectionOf(x.assetType, x.type, x.collection);
  const t = classifyTree({
    section, name: x.name, tags: x.tags, category: x.taxonomy?.category || x.category,
    caption: x.caption, filenames: [].concat(typeof x.archives === 'string' ? x.archives.split('|') : x.archives || []),
  });
  x.tree = { group: t.group, sub: t.sub, evidence: t.evidence, version: VERSION };
  tally(section, t, x.name);
}

// Shared library
const manifestPath = path.join(dist, 'shared-library', 'manifest.json');
const manifest = JSON.parse(fs.readFileSync(manifestPath, 'utf8'));
const d = manifest.dictionaries;
const detailCache = new Map();
const details = n => {
  if (!detailCache.has(n)) {
    if (detailCache.size > 6) detailCache.delete(detailCache.keys().next().value);
    detailCache.set(n, new Map(gz(path.join(dist, 'shared-library', `details-${String(n).padStart(3, '0')}.json.gz`)).map(r => [r.id, r])));
  }
  return detailCache.get(n);
};
const shards = {};
for (const file of manifest.indexFiles) {
  const rows = gz(path.join(dist, 'shared-library', file));
  for (const row of rows) {
    const det = details(row[11]).get(row[0]) || {};
    const section = sectionOf(d.types[row[2]]);
    const t = classifyTree({
      section, name: row[1], tags: row[9], category: d.categories[row[3]], sourceCategory: det.c || '',
      caption: det.cap || row[12], filenames: (det.f || []).map(f => f[0]),
    });
    row.length = Math.max(row.length, 13);
    if (row[13] === undefined) row[13] = null;
    row[14] = nodeIndex(t.group, t.sub);
    row[15] = evIndex(t.evidence);
    row.length = 16;
    tally(section, t, row[1]);
  }
  shards[file] = rows;
}
for (const x of catalog.models) nodeIndex(x.tree.group, x.tree.sub);

manifest.indexEncoding = 'tuple-v1';   // unchanged: fields 14–15 are append-only extensions
manifest.treeVersion = VERSION;
manifest.treeFields = { 14: 'dictionaries.tree index [group, subcategory]', 15: 'dictionaries.treeEvidence index' };
d.tree = nodeList;
d.treeEvidence = evidenceList;
manifest.treeOrder = treeOrder();
manifest.treeSummary = { generatedAt: new Date().toISOString(), keywordPlacements: bySource.keyword, sourceCategoryFallbacks: bySource.fallback, note: 'Rule-based placement from title, tags, caption and filenames; not individually visually reviewed.' };

// Report
const sectionsOrder = ['model', 'scene', 'material_texture', 'hdri', 'revit', 'app', 'course', 'plugin_script', 'unknown'];
const lines = [`# Category tree v2 — placement report`, ``, `Version \`${VERSION}\` · ${catalog.models.length + Object.values(shards).reduce((n, r) => n + r.length, 0)} records · ${bySource.keyword} placed by keyword evidence, ${bySource.fallback} by source-category fallback. Rule-based; not individually visually reviewed. Original source categories are preserved on every record.`, ``];
for (const s of sectionsOrder) {
  const keys = Object.keys(counts).filter(k => k.startsWith(s + '\u001f')).sort((a, b) => counts[b] - counts[a]);
  if (!keys.length) continue;
  lines.push(`## ${s}`, '', '| Group › Subcategory | Records | Examples |', '|---|---:|---|');
  for (const k of keys) { const [, g, sub] = k.split('\u001f'); lines.push(`| ${g} › ${sub} | ${counts[k].toLocaleString('en')} | ${(examples[k] || []).join(' · ').replace(/\|/g, '/')} |`); }
  lines.push('');
}
console.log(JSON.stringify({ records: bySource.keyword + bySource.fallback, ...bySource, nodes: nodeList.length, evidenceStrings: evidenceList.length }));
if (dry) { console.log(lines.slice(0, 60).join('\n')); return; }

fs.writeFileSync(catalogPath, JSON.stringify(catalog));
for (const [file, rows] of Object.entries(shards)) writeGz(path.join(dist, 'shared-library', file), rows);
fs.writeFileSync(manifestPath, JSON.stringify(manifest));
fs.mkdirSync(path.join(root, 'docs'), { recursive: true });
fs.writeFileSync(path.join(root, 'docs', 'taxonomy-report.md'), lines.join('\n') + '\n');
console.log('Applied. Now run: node scripts/build-desktop-release.cjs && node scripts/build-desktop-release.cjs --check');
