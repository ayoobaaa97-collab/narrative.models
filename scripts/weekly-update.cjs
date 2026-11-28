#!/usr/bin/env node
'use strict';
/*
  narrative.models — authoring-side weekly updater (one publisher for the whole studio).

  Default is a DRY RUN: it reads public sources, writes an audit report under updater-runs/<date>/ and changes nothing
  in dist/. Staff PCs never run this; they only read the published desktop-release.json.

    node scripts/weekly-update.cjs                      # dry run + audit report
    node scripts/weekly-update.cjs --commit-cursors     # also advance cursors for channels that were fully covered
    node scripts/weekly-update.cjs --release            # after reviewed imports: run all checks and rebuild desktop-release.json
    options: --pages N (public pages per channel, default 6) --since 2026-11-22 (override cursors) --offline (skip network)

  Never: logs in, posts, downloads model archives, runs installers, buys/claims marketplace items or scrapes Fab APIs.
*/
const fs = require('node:fs');
const path = require('node:path');
const zlib = require('node:zlib');
const { execFileSync } = require('node:child_process');
const { classifyCandidate } = require('./classify_candidate.cjs');

const root = path.resolve(__dirname, '..');
const dist = path.join(root, 'dist');
const args = process.argv.slice(2);
const flag = n => args.includes('--' + n);
const opt = (n, d) => { const i = args.indexOf('--' + n); return i >= 0 ? args[i + 1] : d; };
const today = new Date().toISOString().slice(0, 10);
const outDir = path.resolve(opt('out', path.join(root, 'updater-runs', today)));
const cursorFile = path.join(root, 'authoring', 'source-cursors.json');
const registryFile = path.join(root, 'authoring', 'source-registry.json');
const maxPages = Number(opt('pages', 6));
const UA = 'narrative.models-weekly-check/1.0 (public source audit)';

const readJson = p => JSON.parse(p.endsWith('.gz') ? zlib.gunzipSync(fs.readFileSync(p)) : fs.readFileSync(p));
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function get(url, { json = false, timeout = 20000 } = {}) {
  const ctl = new AbortController(); const t = setTimeout(() => ctl.abort(), timeout);
  try {
    const r = await fetch(url, { headers: { 'User-Agent': UA, Accept: json ? 'application/json' : 'text/html' }, redirect: 'manual', signal: ctl.signal });
    if (r.status >= 300 && r.status < 400) return { ok: false, status: r.status, error: 'redirect to ' + r.headers.get('location') };
    if (!r.ok) return { ok: false, status: r.status };
    return { ok: true, status: r.status, body: json ? await r.json() : await r.text() };
  } catch (e) { return { ok: false, status: 0, error: e.name === 'AbortError' ? 'timeout' : e.message }; }
  finally { clearTimeout(t); }
}

// ---------- Known catalogue state (for duplicates and held IDs) ----------
function loadKnown() {
  const catalog = readJson(path.join(dist, 'catalog.json'));
  const manifest = readJson(path.join(dist, 'shared-library', 'manifest.json'));
  const urls = new Set(), ids = new Map();
  for (const m of catalog.models) {
    for (const s of m.sources || []) { if (s.source) urls.add(s.source); for (const a of s.archiveLinks || []) urls.add(a.source); }
    if (m.source) urls.add(m.source);
    for (const id of [...(m.modelIds || []), ...(m.claimedModelIds || [])]) ids.set(String(id).toLowerCase(), { key: m.id, type: m.assetType, name: m.name });
  }
  for (const f of manifest.indexFiles) for (const row of readJson(path.join(dist, 'shared-library', f))) {
    urls.add(row[5]);
    for (const id of row[10] || []) if (!ids.has(String(id).toLowerCase())) ids.set(String(id).toLowerCase(), { key: 'shared-' + row[0].replace(':', '-'), type: manifest.dictionaries.types[row[2]], name: row[1] });
  }
  const channels = readJson(path.join(dist, 'channels.json'));
  const resources = readJson(path.join(dist, 'resources.json'));
  const fab = readJson(path.join(dist, 'fab-resources.json'));
  return { catalog, manifest, channels, resources, fab, urls, ids };
}

// ---------- Sources and cursors ----------
function sourcesToCheck(known) {
  const list = new Map();
  const add = (username, name, origin) => { if (username && !list.has(username.toLowerCase())) list.set(username.toLowerCase(), { username, name, origin }); };
  for (const [u, info] of Object.entries(known.channels.publicSourceCheck?.sources || {})) add(u, u, 'channels.json publicSourceCheck');
  for (const ch of known.channels.channels) { const m = /t\.me\/([A-Za-z0-9_]{4,})/.exec(ch.url || ''); if (m) add(m[1], ch.name, 'channels.json'); }
  for (const r of known.resources.sources) { const m = /^https:\/\/t\.me\/([A-Za-z0-9_]{4,})\/?$/.exec(r.url || ''); if (m) add(m[1], r.name, 'resources.json'); }
  for (const x of known.catalog.models) for (const s of x.sources || []) { const m = /^https:\/\/t\.me\/([A-Za-z0-9_]{4,})\/\d+/.exec(s.source || ''); if (m) add(m[1], s.channel, 'catalogue source URL'); }
  const registry = fs.existsSync(registryFile) ? readJson(registryFile) : { channels: [] };
  for (const r of registry.channels) if (r.telegram?.username) add(r.telegram.username, r.name, 'source-registry.json');
  const unverified = registry.channels.filter(r => !r.telegram?.username).map(r => ({
    name: r.name, releaseStatus: r.releaseStatus, notes: r.notes || '',
    reason: r.telegram?.channelId ? `Channel ID ${r.telegram.channelId} verified from the shared snapshot; no verified public username — check through the owner-connected collector or a Desktop export`
      : 'Identity not verified — no public check possible; needs the owner-connected collector or a Desktop export',
  }));
  return { channels: [...list.values()], unverified };
}

function loadCursors(known) {
  const c = fs.existsSync(cursorFile) ? readJson(cursorFile) : { schemaVersion: 1, channels: {}, resources: {} };
  for (const [u, s] of Object.entries(known.channels.publicSourceCheck?.sources || {}))
    if (s.publicPageReadable && s.lookbackReached && !c.channels[u.toLowerCase()])
      c.channels[u.toLowerCase()] = { lastSuccessfulCoverageUtc: s.newestVisiblePostAt || s.checkedAt, from: 'channels.json publicSourceCheck ' + known.channels.publicSourceCheck.date };
  return c;
}

// ---------- Telegram public web preview (t.me/s/<channel>) ----------
function parsePosts(html, username) {
  const out = [];
  const blocks = html.split('<div class="tgme_widget_message_wrap').slice(1);
  for (const b of blocks) {
    const post = /data-post="([^"]+)"/.exec(b)?.[1]; if (!post) continue;
    const id = Number(post.split('/')[1]);
    const time = /<time datetime="([^"]+)"/.exec(b)?.[1] || '';
    const textHtml = /<div class="tgme_widget_message_text[^"]*"[^>]*>([\s\S]*?)<\/div>/.exec(b)?.[1] || '';
    const caption = textHtml.replace(/<br\s*\/?>/g, '\n').replace(/<[^>]+>/g, '').replace(/&amp;/g, '&').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&#39;/g, "'").trim();
    const images = [...b.matchAll(/tgme_widget_message_photo_wrap[^"]*"[^>]*background-image:url\('([^']+)'\)/g)].map(m => m[1]).filter(u => u.startsWith('https://'));
    const filenames = [...b.matchAll(/tgme_widget_message_document_title[^>]*>([^<]+)</g)].map(m => m[1].trim());
    const sizes = [...b.matchAll(/tgme_widget_message_document_extra[^>]*>([^<]+)</g)].map(m => m[1].trim());
    const singles = [...b.matchAll(/href="(https:\/\/t\.me\/[^"]+\?single)"/g)].map(m => m[1]);
    out.push({ channel: username, id, url: `https://t.me/${username}/${id}`, time, caption, images, filenames, sizes, groupedPosts: singles });
  }
  return out;
}

async function checkChannel(src, cursorUtc) {
  const result = { username: src.username, name: src.name, origin: src.origin, cursorUtc, pagesChecked: 0, posts: [], status: 'ok', partial: false };
  let before = null;
  for (let page = 0; page < maxPages; page++) {
    const r = await get(`https://t.me/s/${src.username}${before ? '?before=' + before : ''}`);
    result.pagesChecked++;
    if (!r.ok) { result.status = 'inaccessible'; result.error = r.error || 'HTTP ' + r.status; break; }
    const posts = parsePosts(r.body, src.username);
    if (!posts.length) { if (page === 0) { result.status = 'inaccessible'; result.error = 'No public web preview (private, restricted or not a channel)'; } break; }
    const fresh = posts.filter(p => !cursorUtc || p.time > cursorUtc);
    result.posts.push(...fresh);
    const oldest = posts.reduce((a, p) => Math.min(a, p.id), Infinity);
    if (cursorUtc && posts.some(p => p.time && p.time <= cursorUtc)) break;   // lookback reached
    if (!cursorUtc) { result.partial = true; result.note = 'No previous cursor: only the newest page was recorded'; break; }
    before = oldest;
    if (page === maxPages - 1) { result.partial = true; result.note = `Stopped after ${maxPages} pages before reaching the cursor`; }
    await sleep(800);
  }
  result.posts.sort((a, b) => a.id - b.id);
  result.newestPostUtc = result.posts.reduce((a, p) => (p.time > a ? p.time : a), '');
  return result;
}

const ID_RX = /\b\d{5,10}\.[a-f0-9]{8,20}\b/gi;
const NUMERIC_ID_RX = /\b(?:ID|Model ID)[\s:_-]*(\d{5,9})\b/gi;

function analysePost(p, known) {
  const text = p.caption + ' ' + p.filenames.join(' ');
  const claimedIds = [...new Set([...text.matchAll(ID_RX)].map(m => m[0].toLowerCase()))];
  const numericIds = [...new Set([...text.matchAll(NUMERIC_ID_RX)].map(m => m[1]))];
  const suggestion = classifyCandidate({ caption: p.caption, filenames: p.filenames });
  const duplicateOf = known.urls.has(p.url) ? p.url : null;
  const held = claimedIds.filter(id => known.ids.has(id)).map(id => ({ id, existing: known.ids.get(id), reason: 'Claimed ID already catalogued — held for comparison, never auto-merged' }));
  const archiveAssociation = p.filenames.filter(f => claimedIds.some(id => f.toLowerCase().includes(id)) || numericIds.some(id => f.includes(id)))
    .map(f => ({ filename: f, evidence: 'filename carries the explicit claimed ID' }));
  return { ...p, claimedIds, scopedNumericIds: numericIds, suggestion, duplicateOf, held, archiveAssociation };
}

// ---------- Free resource publishers ----------
async function checkFreeResources(sinceUtc) {
  const out = { checkedAt: new Date().toISOString(), polyHaven: { status: 'skipped' }, ambientCG: { status: 'skipped' } };
  const sinceEpoch = Date.parse(sinceUtc) / 1000;
  const ph = await get('https://api.polyhaven.com/assets?t=hdris', { json: true });
  out.polyHaven = ph.ok ? {
    status: 'ok', source: 'https://polyhaven.com/hdris', license: 'CC0 (Poly Haven license page)', licenseUrl: 'https://polyhaven.com/license',
    newSince: Object.entries(ph.body).filter(([, a]) => a.date_published > sinceEpoch).map(([id, a]) => ({ id, name: a.name, url: `https://polyhaven.com/a/${id}`, published: new Date(a.date_published * 1000).toISOString(), categories: a.categories })),
    total: Object.keys(ph.body).length,
  } : { status: 'inaccessible', error: ph.error || 'HTTP ' + ph.status };
  const acg = await get('https://ambientcg.com/api/v2/full_json?type=Material&limit=100&sort=Latest', { json: true });
  out.ambientCG = acg.ok ? {
    status: 'ok', source: 'https://ambientcg.com/list?type=Material', license: 'CC0 1.0', licenseUrl: 'https://docs.ambientcg.com/license/',
    newSince: acg.body.foundAssets.filter(a => Date.parse(a.releaseDate.replace(' ', 'T') + 'Z') > Date.parse(sinceUtc)).map(a => ({ id: a.assetId, name: a.displayName || a.assetId, url: `https://ambientcg.com/view?id=${a.assetId}`, released: a.releaseDate, category: a.displayCategory })),
    total: acg.body.numberOfResults,
  } : { status: 'inaccessible', error: acg.error || 'HTTP ' + acg.status };
  return out;
}

function checkFab(fab) {
  const issues = [];
  const uuid = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
  for (const i of fab.items) {
    if (!uuid.test(i.id) || i.url !== 'https://www.fab.com/listings/' + i.id) issues.push(`${i.title}: listing URL/UUID mismatch`);
    if (i.publisher !== 'Quixel Megascans') issues.push(`${i.title}: publisher is not Quixel Megascans`);
    const age = (Date.now() - Date.parse(i.priceCheckedAt)) / 864e5;
    if (age > 8) issues.push(`${i.title}: price last checked ${i.priceCheckedAt} (${Math.round(age)} days) — recheck in a browser`);
  }
  return {
    sellerUrl: fab.sellerUrl, freeBrowseUrl: fab.freeBrowseUrl, listings: fab.items.length, issues,
    procedure: 'Open the free filter in a browser, compare listings by canonical UUID, record price/tier/formats/licence and the check date in dist/fab-resources.json. No account, claim or checkout automation.',
  };
}

// ---------- Release checks ----------
function runReleaseChecks() {
  const steps = [['validate_shared_import.cjs'], ['check_catalogue_loading.cjs'], ['check_site.cjs'], ['build-desktop-release.cjs'], ['build-desktop-release.cjs', '--check']];
  return steps.map(([s, ...a]) => {
    try { return { step: [s, ...a].join(' '), ok: true, output: execFileSync(process.execPath, [path.join(__dirname, s), ...a], { encoding: 'utf8' }).trim() }; }
    catch (e) { return { step: [s, ...a].join(' '), ok: false, output: (e.stdout || '') + (e.stderr || e.message) }; }
  });
}

// ---------- Report ----------
function writeReport(report) {
  fs.mkdirSync(outDir, { recursive: true });
  fs.writeFileSync(path.join(outDir, 'audit.json'), JSON.stringify(report, null, 2));
  const s = report.summary;
  const rows = report.channels.map(c => `<tr><td>${esc(c.name)}<br><small>@${esc(c.username)}</small></td><td>${esc(c.status)}${c.partial ? ' · <b>partial</b>' : ''}${c.error ? '<br><small>' + esc(c.error) + '</small>' : ''}</td><td>${esc(c.cursorUtc || '—')}</td><td>${c.pagesChecked}</td><td>${c.posts.length}</td><td>${esc(c.note || '')}</td></tr>`).join('');
  const posts = report.channels.flatMap(c => c.posts).map(p => `<tr><td><a href="${esc(p.url)}">${esc(p.url)}</a><br><small>${esc(p.time)}</small></td><td>${p.images[0] ? `<img src="${esc(p.images[0])}" width="120" loading="lazy" alt="">` : '—'}</td><td><pre>${esc(p.caption.slice(0, 600))}</pre>${p.filenames.length ? '<small>Files: ' + esc(p.filenames.join(' | ')) + '</small>' : ''}</td><td>${esc(p.suggestion.decision)} · <b>${esc(p.suggestion.type)}</b><br><small>${esc(p.suggestion.reasons.join('; '))}</small></td><td>${esc(p.claimedIds.concat(p.scopedNumericIds).join(', ') || '—')}${p.held.length ? '<br><b>held</b>: ' + esc(p.held.map(h => h.id + ' ↔ ' + h.existing.key).join(', ')) : ''}${p.duplicateOf ? '<br><b>duplicate</b>' : ''}${p.archiveAssociation.length ? '<br>archive: ' + esc(p.archiveAssociation.map(a => a.filename).join(', ')) : ''}</td></tr>`).join('');
  const free = r => r.status !== 'ok' ? esc(r.status + ' ' + (r.error || '')) : `${r.newSince.length} new since cursor (of ${r.total}) · licence ${esc(r.license)}<ul>${r.newSince.slice(0, 40).map(a => `<li><a href="${esc(a.url)}">${esc(a.name)}</a> ${esc(a.published || a.released || '')}</li>`).join('')}</ul>`;
  const html = `<!doctype html><meta charset="utf-8"><title>narrative.models weekly source check ${esc(report.runAt.slice(0, 10))}</title>
<style>body{font:14px/1.5 Manrope,Segoe UI,sans-serif;color:#282722;background:#f1ede4;margin:32px}table{border-collapse:collapse;width:100%;background:#fff}td,th{border:1px solid #d7d0c3;padding:6px 8px;vertical-align:top;text-align:left}pre{white-space:pre-wrap;margin:0;font:12px/1.4 Consolas,monospace}h1{font-family:'Instrument Serif',serif;font-weight:400;font-size:40px}small{color:#62594e}.warn{color:#8e4c34}</style>
<h1>Weekly source check · ${esc(report.runAt.slice(0, 10))}</h1>
<p><b>${report.mode}</b> · ${s.channelsChecked} channels checked, ${s.inaccessible} inaccessible, ${s.partial} partial · ${s.newPosts} new posts · ${s.suggestedAdditions} suggested additions · ${s.excluded} excluded (promotions/software cracks) · ${s.duplicates} duplicates · ${s.heldIds} held IDs. ${report.mode === 'dry-run' ? 'Nothing was published and no cursor moved.' : ''}</p>
<p class="warn">A partial public check remains partial. Inaccessible channels keep their last successful cursor. Suggestions require visual review before import (authoring/import_public_previews.py, reviewed_overrides.json).</p>
<h2>Channels</h2><table><tr><th>Channel</th><th>Status</th><th>Cursor (last successful coverage)</th><th>Pages</th><th>New posts</th><th>Note</th></tr>${rows}</table>
<h2>Requested channels without a verified public identity</h2><ul>${report.unverified.map(u => `<li>${esc(u.name)} — ${esc(u.releaseStatus)} · ${esc(u.reason)}${u.notes ? ' · ' + esc(u.notes) : ''}</li>`).join('')}</ul>
<h2>New posts</h2><table><tr><th>Exact post</th><th>Image</th><th>Original caption</th><th>Suggestion</th><th>IDs / evidence</th></tr>${posts}</table>
<h2>Free resources (original publishers)</h2><p>Poly Haven HDRIs: ${free(report.freeResources.polyHaven)}</p><p>ambientCG materials: ${free(report.freeResources.ambientCG)}</p>
<h2>Quixel Megascans on Fab</h2><p>${report.fab.listings} curated listings · <a href="${esc(report.fab.sellerUrl)}">seller</a> · <a href="${esc(report.fab.freeBrowseUrl)}">free filter</a><br>${esc(report.fab.procedure)}</p><ul>${report.fab.issues.map(i => `<li>${esc(i)}</li>`).join('') || '<li>No structural issues</li>'}</ul>
${report.releaseChecks ? `<h2>Release checks</h2><ul>${report.releaseChecks.map(c => `<li>${c.ok ? '✓' : '✗'} ${esc(c.step)}<pre>${esc(c.output)}</pre></li>`).join('')}</ul>` : ''}`;
  fs.writeFileSync(path.join(outDir, 'audit.html'), html);
}

async function main() {
  const known = loadKnown();
  const { channels, unverified } = sourcesToCheck(known);
  const cursors = loadCursors(known);
  const since = opt('since', null);
  const report = { runAt: new Date().toISOString(), timezoneNote: 'Scheduled for Sunday ~08:00 Asia/Bahrain (05:00 UTC)', mode: flag('commit-cursors') ? 'cursor-commit' : 'dry-run', channels: [], unverified };
  if (!flag('offline')) {
    for (const src of channels) {
      const cursor = since ? new Date(since).toISOString() : cursors.channels[src.username.toLowerCase()]?.lastSuccessfulCoverageUtc || null;
      process.stdout.write(`checking @${src.username} since ${cursor || '(no cursor)'} … `);
      const r = await checkChannel(src, cursor);
      r.posts = r.posts.map(p => analysePost(p, known));
      console.log(`${r.status}${r.partial ? ' (partial)' : ''}, ${r.posts.length} new`);
      report.channels.push(r);
    }
    const oldest = since || Object.values(cursors.channels).map(c => c.lastSuccessfulCoverageUtc).sort()[0] || new Date(Date.now() - 7 * 864e5).toISOString();
    report.freeResources = await checkFreeResources(cursors.resources.lastSuccessfulCoverageUtc || oldest);
  } else report.freeResources = { polyHaven: { status: 'skipped (offline)' }, ambientCG: { status: 'skipped (offline)' } };
  report.fab = checkFab(known.fab);
  const posts = report.channels.flatMap(c => c.posts);
  report.summary = {
    channelsChecked: report.channels.length, inaccessible: report.channels.filter(c => c.status !== 'ok').length, partial: report.channels.filter(c => c.partial).length,
    newPosts: posts.length, suggestedAdditions: posts.filter(p => p.suggestion.decision === 'review' && !p.duplicateOf).length,
    excluded: posts.filter(p => p.suggestion.decision === 'exclude').length, duplicates: posts.filter(p => p.duplicateOf).length,
    heldIds: posts.reduce((n, p) => n + p.held.length, 0), unverifiedRequestedChannels: unverified.length,
    catalogueEntries: known.catalog.models.length + known.manifest.importedRecords, baseRecords: known.catalog.models.length,
    sharedRecords: known.manifest.importedRecords, quarantined: known.manifest.quarantinedRecords, fabListings: known.fab.items.length,
  };
  if (flag('release')) report.releaseChecks = runReleaseChecks();
  if (flag('commit-cursors')) {
    for (const c of report.channels) if (c.status === 'ok' && !c.partial && c.newestPostUtc)
      cursors.channels[c.username.toLowerCase()] = { lastSuccessfulCoverageUtc: c.newestPostUtc, from: 'weekly-update ' + report.runAt };
    if (report.freeResources.polyHaven?.status === 'ok' && report.freeResources.ambientCG?.status === 'ok') cursors.resources.lastSuccessfulCoverageUtc = report.runAt;
    fs.writeFileSync(cursorFile, JSON.stringify(cursors, null, 2));
  }
  writeReport(report);
  console.log(JSON.stringify(report.summary));
  console.log('Audit: ' + path.join(outDir, 'audit.html'));
  if (report.releaseChecks?.some(c => !c.ok)) process.exitCode = 1;
}

main().catch(e => { console.error(e); process.exitCode = 1; });
