/* narrative.models moodboard reader.
   Upload a moodboard PDF: each page's zone and its element key are read in this browser (PDF.js), every element is
   placed in the library's category tree with the same keyword rules as the catalogue, and the closest library records
   are listed under the zone they belong to. The PDF is never uploaded or stored. Matches are rule-based, not visual. */
(function (root) {
  'use strict';
  const RULES = root.MOODBOARD_RULES || (typeof require === 'function' ? require('./moodboard-rules.js') : null);
  const SEP = ' › ';

  // ---------- rule compilation (same term syntax as scripts/taxonomy_v2.cjs) ----------
  const B = '(?<![\\p{L}\\p{N}])', E = '(?![\\p{L}\\p{N}])';
  function source(terms) {
    const parts = terms.map(t => {
      const stem = t.endsWith('*');
      const w = t.split('*').map(p => p.replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/ /g, '[\\s_-]*')).join('[\\p{L}\\p{N}]*');
      const arabic = /[\u0600-\u06ff]/.test(w) ? '(?:ال)?' : '';
      if (stem) return arabic + w;
      if (t.includes('*')) return arabic + w + E;
      return arabic + w + (/^[a-z]/.test(w) ? '(?:e?s)?' : '') + E;
    });
    return B + '(?:' + parts.join('|') + ')';
  }
  const compile = list => list.map(([group, sub, terms], order) => ({ group, sub, terms, order, re: new RegExp(source(terms), 'giu') }));

  // Designer vocabulary used on moodboards that the catalogue rules do not need. Checked before the catalogue rules.
  const EXTRA_MODELS = [
    ['Lighting', 'Wall lights', ['uplight', 'wall washer', 'wall wash*', 'picture light']],
    ['Lighting', 'Technical lighting', ['cove light*', 'concealed light*', 'led profile', 'strip light*', 'light channel', 'step light*']],
    ['Lighting', 'Pendant lights', ['pendant light']],
    ['Bathroom', 'Faucets & mixers', ['fittings', 'tapware', 'brassware', 'taps', 'shower set']],
    ['Bathroom', 'Bathtubs', ['bathing form', 'oval bath', 'freestanding tub']],
    ['Bathroom', 'Washbasins', ['vessel basin', 'integrated basin']],
    ['Furniture', 'TV walls & media units', ['media wall', 'media cabinet', 'media partition', 'media']],
    ['Architecture & exterior', 'Doors', ['sliding leaf', 'pocket door', 'sliding door', 'door leaf', 'concealed door']],
    ['Furniture', 'Wardrobes & cabinets', ['joinery', 'storage', 'linen tower', 'tall unit', 'cupboards', 'cabinetry', 'wardrobe', 'fronts']],
    ['Furniture', 'Other soft seating', ['seat', 'window seat']],
    ['Kitchen', 'Kitchen sets', ['peninsula', 'kitchen island']],
    ['Kitchen', 'Kitchen appliances', ['appliance*', 'cooking wall']],
    ['Decoration', '3D wall panels', ['louver', 'louvre', 'slatted', 'slat', 'fluted', 'panelling', 'paneling', 'folding partition', 'timber screen', 'screen panel']],
    ['Decoration', 'Decorative sets', ['basket']],
    ['Decoration', 'Wall art & frames', ['art', 'art wall', 'artwork']],
    ['Decoration', 'Pillows & throws', ['textiles', 'bedding']],
    ['Architecture & exterior', 'Outdoor furniture', ['lounger', 'outdoor sofa', 'teak sofa', 'rope chair']],
    ['Architecture & exterior', 'Landscape & paving', ['canopy', 'coping', 'stepping stone', 'driveway', 'pergola']],
    ['Architecture & exterior', 'Railings & fences', ['handrail', 'balustrade', 'garage gate']],
    ['Plants', 'Outdoor plants', ['planting', 'understory', 'foliage']],
  ];
  // Zone names → full-scene placement (checked before the catalogue scene rules).
  const EXTRA_SCENES = [
    ['Interior scenes', 'Bathrooms & spa', ['wash', 'wc', 'bath', 'bathroom', 'powder room']],
    ['Interior scenes', 'Bedrooms', ['bedroom', 'maid room', 'guest room']],
    ['Interior scenes', 'Living rooms', ['majlis', 'family hall', 'living hall', 'living', 'family', 'multipurpose room', 'tv room']],
    ['Interior scenes', 'Kitchens & dining', ['kitchen', 'dining', 'pantry']],
    ['Interior scenes', 'Offices & workspaces', ['office', 'library', 'study']],
    ['Interior scenes', 'Hallways & other rooms', ['foyer', 'entrance', 'mudroom', 'lobby', 'stair', 'landing', 'corridor', 'dressing', 'laundry', 'store', 'service']],
    ['Exterior scenes', 'Landscape & gardens', ['garden', 'pool', 'terrace', 'courtyard', 'carport', 'garage', 'roof terrace', 'outdoor']],
  ];
  const MODEL = RULES ? [...compile(EXTRA_MODELS), ...compile(RULES.models).map(r => ({ ...r, order: r.order + 1000 }))] : [];
  const MATERIAL = RULES ? compile(RULES.materials) : [];
  const SCENE = RULES ? [...compile(EXTRA_SCENES), ...compile(RULES.scenes).map(r => ({ ...r, order: r.order + 1000 }))] : [];

  const STOP = new Set('with and the for from into onto of to in on at by a an or as its it is are be this that these those plus one two three four five six seven eight nine ten each per all our your their very more less same both shared small tall full height soft warm simple quiet practical clear regular layered light dark deep long low high wide slim slender subtle restrained rhythm character detail details direction finish finishes tone tones option options accent accents element elements daily focal point used use above below left right side'.split(' '));

  const COLOURS = new Set('white ivory cream offwhite beige sand taupe greige grey gray black dark pale blue green sage olive pink blush rust brown tan gold golden brass bronze silver natural neutral warm cool'.split(' '));
  const fold = v => String(v ?? '').normalize('NFKD').replace(/[\u0300-\u036f\u064b-\u065f]/g, '').toLocaleLowerCase().replace(/[_ـ]/g, ' ').replace(/\s+/g, ' ').trim();
  // "light oak", "light grey" describe a colour, not a lamp.
  const clean = v => fold(v).replace(/\blight(?=[\s-]+(?:oak|wood|timber|walnut|ash|grey|gray|stone|tone|textured|matrix|natural|beige|cream|ivory|sand|colou?r|finish|floor|paving|aggregate|terrazzo|tile|porcelain|plaster|base|worktop|countertop|counter|top|surface|fronts?|shelving|cabinetry|joinery|veneer)\b)/g, 'pale').replace(/\b(?:architectural|arched|design|spatial)\s+character\b/g, ' ');
  const tokens = v => [...new Set(clean(v).split(/[^\p{L}\p{N}]+/u).filter(t => t.length > 2 && !STOP.has(t) && !/^\d+$/.test(t)))].map(t => /(?:ch|sh|x)es$/.test(t) ? t.slice(0, -2) : t.length > 4 && t.endsWith('s') && !t.endsWith('ss') ? t.slice(0, -1) : t);
  const titleCase = s => s.toLowerCase().replace(/(^|[\s+/&(-])(\p{L})/gu, (m, a, b) => a + b.toUpperCase());

  // All rule hits in a phrase, more specific rules first, no overlapping spans.
  function hits(rules, phrase) {
    const found = [];
    for (const r of rules) { r.re.lastIndex = 0; for (const m of phrase.matchAll(r.re)) found.push({ rule: r, start: m.index, end: m.index + m[0].length, term: m[0] }); }
    found.sort((a, b) => a.rule.order - b.rule.order || a.start - b.start);
    const kept = [];
    for (const h of found) if (!kept.some(k => h.start < k.end && k.start < h.end)) kept.push(h);
    return kept;
  }
  const PHRASE_SPLIT = /\s*(?:\+|&|,|;|\.|\band\b|\bwith\b|\bplus\b)\s*/;
  // The head noun of an English phrase comes last: "oak slat headboard" is a headboard.
  function objectsIn(text) {
    const out = [];
    for (const phrase of clean(text).split(PHRASE_SPLIT).filter(Boolean)) {
      const all = hits(MODEL, phrase);
      let cut = phrase.length;
      for (const m of phrase.matchAll(/\b(?:in|on|for|of|from|to|at|under|over|above|below|behind|beside|around)\b/g)) if (!all.some(h => m.index >= h.start && m.index < h.end)) { cut = m.index; break; }
      const head = all.filter(h => h.start < cut), h = (head.length ? head : all).sort((a, b) => b.start - a.start)[0];
      if (h && !out.some(o => o.group === h.rule.group && o.sub === h.rule.sub)) out.push({ group: h.rule.group, sub: h.rule.sub, term: h.term });
    }
    return out;
  }
  function contextual(objects, zone, text) {
    const z = fold(zone && zone.name), outdoor = /garden|exterior|landscape/i.test(zone && zone.board || '');
    const kitchen = /kitchen|pantry|laundry|bar\b/.test(z), t = fold(text);
    return objects.filter(o => !(o.sub === 'Urban environment' && !outdoor) && o.sub !== 'People & characters' && !(o.sub === 'Wall art & frames' && /^frames?$/.test(o.term) && !/\b(?:art|picture|photo|painting)/.test(t))).map(o => {
      if (kitchen && o.sub === 'Washbasins') return { ...o, group: 'Kitchen', sub: 'Sinks' };
      if (kitchen && o.sub === 'Faucets & mixers') return { ...o, group: 'Kitchen', sub: 'Kitchen faucets' };
      if (/kitchen|pantry/.test(z) && o.sub === 'Wardrobes & cabinets') return { ...o, group: 'Kitchen', sub: 'Kitchen sets' };
      return o;
    });
  }

  /** Classify one moodboard element: the title decides first, the description fills in. */
  function materialsIn(text) {
    const out = [];
    for (const h of hits(MATERIAL, clean(text))) if (!out.some(m => m.sub === h.rule.sub)) out.push({ group: h.rule.group, sub: h.rule.sub, term: h.term });
    return out;
  }
  function classifyElement(el, zone) {
    const desc = el.description || '', all = el.title + ' ' + desc, outdoor = /garden|exterior|landscape/i.test(zone && zone.board || '');
    const ctx = list => contextual(list, zone, all);
    const keepMat = list => list.filter(m => !(m.sub === 'Ground & nature' && /^sands?$/.test(m.term) && !outdoor));
    const tObj = ctx(objectsIn(el.title)), tMat = keepMat(materialsIn(el.title)), dObj = ctx(objectsIn(desc)), allMat = keepMat(materialsIn(all));
    let objects = [], extra = [], kind, from;
    if (tObj.length) { objects = tObj; kind = tObj[0].group; from = 'title'; }
    else if (tMat.length) { kind = 'Material / finish'; from = 'title'; extra = dObj.slice(0, 2); }
    else if (dObj.length) { objects = dObj; kind = dObj[0].group; from = 'description'; }
    else if (allMat.length) { kind = 'Material / finish'; from = 'description'; }
    else { kind = 'Architectural idea'; from = ''; }
    return { objects: objects.slice(0, 3), materials: allMat.slice(0, 3), extra, kind, from, rank: tokens(all) };
  }
  function classifyZone(zone) {
    const outdoor = /garden|exterior|landscape/i.test(zone.board || ''), h = hits(SCENE, clean(zone.name))[0];
    if (h && (!outdoor || h.rule.group === 'Exterior scenes')) return { group: h.rule.group, sub: h.rule.sub, term: h.term };
    return outdoor ? { group: 'Exterior scenes', sub: 'Landscape & gardens', term: 'garden board' } : h ? { group: h.rule.group, sub: h.rule.sub, term: h.term } : null;
  }

  // ---------- page parsing ----------
  // A page is {num, width, height, items:[{str,x,y,w,h}]}, y measured from the top to the text baseline.
  const NUM = /^\d{1,2}$/;
  function lines(items) {
    const sorted = [...items].sort((a, b) => a.y - b.y || a.x - b.x), out = [];
    for (const it of sorted) {
      const last = out[out.length - 1];
      if (last && Math.abs(last.y - it.y) <= 2.5) { last.items.push(it); last.text = last.items.sort((a, b) => a.x - b.x).map(i => i.str.trim()).join(' '); }
      else out.push({ y: it.y, x: it.x, h: it.h, items: [it], text: it.str.trim() });
    }
    return out;
  }
  function parsePage(page) {
    const items = page.items.filter(i => i.str && i.str.trim());
    const blob = items.map(i => i.str).join(' \n ');
    const zoneItem = items.find(i => /^\s*\d{1,2}\s*\/\s*\p{L}.{1,70}$/u.test(i.str));
    const zoneMatch = zoneItem && zoneItem.str.trim().match(/^(\d{1,2})\s*\/\s*(.+)$/);
    const board = (blob.match(/\b(interior|garden|service|exterior|landscape|outdoor)\s*(?:\n\s*)?moodboard\b/i) || [])[1] || '';
    const floor = (blob.match(/\b(ground|first|second|third|upper|roof|basement|mezzanine)\s+floor\b/i) || [])[0] || '';
    const project = items.map(i => i.str.replace(/\s+/g, '')).find(s => /^[A-Z]{1,4}_?\d{2,4}$/.test(s)) || '';
    const head = items.find(i => /element\s*key|material\s*\+?\s*element|^\s*(?:key|legend)\s*$/i.test(i.str));
    const zone = { page: page.num, number: zoneMatch ? zoneMatch[1] : '', name: zoneMatch ? titleCase(zoneMatch[2].trim()) : '', board: board ? titleCase(board) : '', floor: floor ? titleCase(floor) : '', project, caption: '', elements: [], markers: {}, keyX: head ? head.x : page.width };
    const caption = items.filter(i => (i.str.match(/ \/ /g) || []).length >= 2 && i.str === i.str.toUpperCase() && !/zone|floor|scale/i.test(i.str)).sort((a, b) => b.str.length - a.str.length)[0];
    if (caption) zone.caption = titleCase(caption.str.trim());
    if (head) {
      const keyX = head.x - 6;
      const below = items.filter(i => i.x >= keyX && i.y > head.y + 2);
      const stop = below.filter(i => /zone location|close-?up|not to scale|^\s*(?:ground|first|upper|roof)\s+floor\b|plan\b/i.test(i.str)).map(i => i.y).sort((a, b) => a - b)[0] ?? Infinity;
      const col = below.filter(i => i.y < stop - 2);
      const nums = col.filter(i => NUM.test(i.str.trim()) && i.x < head.x + 24).sort((a, b) => a.y - b.y);
      const text = lines(col.filter(i => !nums.includes(i)));
      const titleIdx = nums.map(n => { let best = -1, gap = 12; text.forEach((l, k) => { const g = Math.abs((l.y - l.h / 2) - (n.y - n.h / 2)); if (g < gap) { gap = g; best = k; } }); return best; });
      nums.forEach((n, k) => {
        const t = titleIdx[k]; if (t < 0) return;
        const next = titleIdx.slice(k + 1).find(v => v > t) ?? text.length;
        zone.elements.push({ number: n.str.trim().padStart(2, '0'), title: text[t].text, description: text.slice(t + 1, next).map(l => l.text).join(' ') });
      });
      // Numbered markers placed on the collage (left of the key, not the large page number in the margin).
      for (const el of zone.elements) {
        const m = items.filter(i => i.str.trim() === el.number || i.str.trim() === String(+el.number)).filter(i => i.x < head.x - 20 && i.x > page.width * 0.06 && i.h < 16).sort((a, b) => a.h - b.h)[0];
        if (m) zone.markers[el.number] = { x: m.x + m.w / 2, y: m.y - m.h / 2 };
      }
    }
    if (!zone.elements.length) {
      // No element key: use the phrases of the caption and short text lines that name something the library knows.
      const phrases = uniqText([...(zone.caption ? zone.caption.split('/') : []), ...lines(items).map(l => l.text)].map(s => s.trim()).filter(s => s.length > 2 && s.length < 60 && !NUM.test(s) && s !== zone.name));
      let n = 0;
      for (const p of phrases) if (objectsIn(p).length || hits(MATERIAL, clean(p)).length) zone.elements.push({ number: String(++n).padStart(2, '0'), title: titleCase(p), description: '', inferred: true });
      zone.elements = zone.elements.slice(0, 12);
    }
    if (!zone.name) zone.name = 'Page ' + page.num;
    return zone;
  }
  function uniqText(a) { const seen = new Set(); return a.filter(s => { const k = fold(s); if (seen.has(k)) return false; seen.add(k); return true; }); }
  function parseDocument(pages) {
    const zones = pages.map(parsePage).filter(z => z.elements.length);
    const project = pages.map(p => parsePage(p).project).find(Boolean) || '';
    zones.forEach(z => { z.project = z.project || project; z.elements.forEach(el => { el.match = classifyElement(el, z); }); z.scene = classifyZone(z); });
    return { project, zones };
  }

  // ---------- library matching ----------
  let nodeIndex = null, indexedLength = -1;
  function index(data) {
    if (nodeIndex && indexedLength === data.length) return nodeIndex;
    nodeIndex = new Map();
    for (const x of data) { const k = (x._group || '') + SEP + (x._tsub || ''); let a = nodeIndex.get(k); if (!a) nodeIndex.set(k, a = []); a.push(x); }
    indexedLength = data.length;
    return nodeIndex;
  }
  function rank(list, rankTerms, nameTerms, imageOk, limit) {
    const scored = [];
    for (let i = 0; i < list.length; i++) {
      const x = list[i], nm = fold(x.name), s = x._search || nm;
      let sc = 0;
      for (const t of nameTerms) if (t && nm.includes(t)) sc += 6;
      for (const t of rankTerms) { if (nm.includes(t)) sc += 3; else if (s.includes(t)) sc += 1.5; }
      if (imageOk(x)) sc += 1;
      if (x._review === 'reviewed') sc += 0.5;
      scored.push([sc, i]);
    }
    scored.sort((a, b) => b[0] - a[0] || a[1] - b[1]);
    return scored.slice(0, limit).map(([score, i]) => ({ x: list[i], score }));
  }
  function matchesFor(data, el, opts = {}) {
    const idx = index(data), limit = opts.limit || 6, imageOk = opts.imageOk || (() => true), m = el.match, groups = [];
    for (const o of m.objects) {
      const list = idx.get(o.group + SEP + o.sub) || [];
      groups.push({ kind: 'object', group: o.group, sub: o.sub, term: o.term, total: list.length, top: rank(list, m.rank, [fold(o.term)], imageOk, limit) });
    }
    if (!m.objects.length) for (const o of [...m.materials.map(x => ({ ...x, k: 'material' })), ...(m.extra || []).map(x => ({ ...x, k: 'object' }))]) {
      const list = idx.get(o.group + SEP + o.sub) || [];
      groups.push({ kind: o.k, group: o.group, sub: o.sub, term: o.term, total: list.length, top: rank(list, m.rank, [fold(o.term)], imageOk, limit) });
    }
    const nouns = (el.title ? tokens(el.title) : m.rank).filter(t => !COLOURS.has(t)).slice(0, 3);
    if (!groups.length && nouns.length) {
      // No category: whole-word hits on the title's own nouns in record names, models only.
      const res = nouns.map(t => new RegExp('(?<![\\p{L}\\p{N}])' + t.replace(/[.*+?^${}()|[\]\\]/g, '\\$&') + '(?:e?s|e?d|ing|way)?(?![\\p{L}\\p{N}])', 'u'));
      const list = data.filter(x => (x._section === 'model' || x._section === 'revit') && res.some(r => r.test(fold(x.name))));
      groups.push({ kind: 'keyword', group: '', sub: '', term: nouns.join(', '), total: list.length, top: rank(list, m.rank, nouns, imageOk, limit) });
    }
    return groups;
  }
  function scenesFor(data, zone, opts = {}) {
    if (!zone.scene) return null;
    const list = index(data).get(zone.scene.group + SEP + zone.scene.sub) || [];
    const terms = tokens(zone.caption + ' ' + zone.elements.map(e => e.title).join(' '));
    return { ...zone.scene, total: list.length, top: rank(list, terms, [], opts.imageOk || (() => true), opts.limit || 6) };
  }

  const core = { parsePage, parseDocument, classifyElement, classifyZone, matchesFor, scenesFor, objectsIn, tokens, fold, SEP, rulesVersion: RULES && RULES.version };
  if (typeof module === 'object' && module.exports) { module.exports = core; return; }
  root.NarrativeMoodboard = core;

  // ---------- browser UI ----------
  const doc = root.document;
  if (!doc || !doc.getElementById('moodboardDialog')) return;
  const q = s => doc.querySelector(s);
  const escH = v => String(v ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const imgOk = x => typeof image === 'function' && !!image(x.image);
  let state = null, running = 0;

  const base = new URL('.', doc.baseURI);
  let pdfjs = null;
  async function loadPdfjs() {
    if (pdfjs) return pdfjs;
    pdfjs = await import(new URL('vendor/pdfjs/pdf.min.mjs', base).href);
    pdfjs.GlobalWorkerOptions.workerSrc = new URL('vendor/pdfjs/pdf.worker.min.mjs', base).href;
    return pdfjs;
  }
  const status = s => { q('#moodboardStatus').textContent = s; };
  const waitLibrary = () => new Promise(resolve => {
    const ok = () => typeof data !== 'undefined' && data.length && !(typeof libraryLoading !== 'undefined' && libraryLoading);
    if (ok()) return resolve();
    const t = setInterval(() => { if (ok()) { clearInterval(t); resolve(); } else status('Waiting for the full library to finish loading… ' + (typeof data !== 'undefined' ? data.length.toLocaleString() : '0') + (typeof expectedTotal !== 'undefined' && expectedTotal ? ' of ' + expectedTotal.toLocaleString() : '')); }, 400);
  });

  async function readPdf(file) {
    const run = ++running;
    if (!/\.pdf$/i.test(file.name) && file.type !== 'application/pdf') { status('Choose a PDF moodboard.'); return; }
    if (file.size > 300 * 1024 * 1024) { status('This PDF is larger than the supported 300 MB.'); return; }
    q('#moodboardResults').innerHTML = ''; q('#moodboardSummary').hidden = true;
    status('Opening ' + file.name + ' in this browser…');
    let pdf;
    try {
      const lib = await loadPdfjs();
      pdf = await lib.getDocument({ data: new Uint8Array(await file.arrayBuffer()), isEvalSupported: false, wasmUrl: new URL('vendor/pdfjs/wasm/', base).href }).promise;
    } catch (e) { status('This PDF could not be read: ' + (e && e.message || e)); return; }
    const pages = [];
    for (let n = 1; n <= pdf.numPages; n++) {
      if (run !== running) return;
      status('Reading page ' + n + ' of ' + pdf.numPages + '…');
      const p = await pdf.getPage(n), v = p.getViewport({ scale: 1 }), tc = await p.getTextContent();
      pages.push({ num: n, width: v.width, height: v.height, items: tc.items.filter(i => i.str && i.str.trim()).map(i => ({ str: i.str, x: i.transform[4], y: v.height - i.transform[5], w: i.width, h: i.height })) });
    }
    const parsed = parseDocument(pages);
    if (!parsed.zones.length) { status('No zones or element keys were found in this PDF. Moodboards with a numbered element key per page read best.'); return; }
    await waitLibrary();
    if (run !== running) return;
    status('Matching ' + parsed.zones.reduce((n, z) => n + z.elements.length, 0) + ' elements against ' + data.length.toLocaleString() + ' library records…');
    await new Promise(r => setTimeout(r, 30));
    for (const z of parsed.zones) { for (const el of z.elements) el.groups = matchesFor(data, el, { imageOk: imgOk }); z.scenes = scenesFor(data, z, { imageOk: imgOk }); }
    state = { file: file.name, ...parsed };
    render();
    status('Read ' + file.name + ': ' + parsed.zones.length + ' zones, ' + parsed.zones.reduce((n, z) => n + z.elements.length, 0) + ' elements. Rendering zone previews…');
    // Page thumbnails and element close-ups, filled in as each page renders.
    for (const z of parsed.zones) {
      if (run !== running) return;
      try { await pictures(pdf, z); } catch { /* previews are optional */ }
    }
    if (run === running) status('Read ' + file.name + ': ' + parsed.zones.length + ' zones, ' + parsed.zones.reduce((n, z) => n + z.elements.length, 0) + ' elements. The PDF stayed in this browser.');
  }
  async function pictures(pdf, z) {
    const page = await pdf.getPage(z.page), scale = 1.4, v = page.getViewport({ scale });
    const canvas = doc.createElement('canvas'); canvas.width = Math.ceil(v.width); canvas.height = Math.ceil(v.height);
    const ctx = canvas.getContext('2d');
    await page.render({ canvas, canvasContext: ctx, viewport: v }).promise;
    const shot = (sx, sy, sw, sh, w) => { const c = doc.createElement('canvas'); c.width = w; c.height = Math.round(w * sh / sw); c.getContext('2d').drawImage(canvas, sx, sy, sw, sh, 0, 0, c.width, c.height); return c.toDataURL('image/jpeg', 0.82); };
    const thumb = q(`[data-mb-thumb="${z.page}"]`); if (thumb) { thumb.src = shot(0, 0, canvas.width, canvas.height, 520); thumb.hidden = false; }
    const side = v.width * 0.2;
    for (const el of z.elements) {
      const m = z.markers[el.number], holder = q(`[data-mb-crop="${z.page}-${el.number}"]`);
      if (!m || !holder) continue;
      const cx = m.x * scale, cy = m.y * scale, right = Math.min(z.keyX * scale - 10, canvas.width);
      const sx = Math.max(0, Math.min(cx - side / 2, right - side)), sy = Math.max(0, Math.min(cy - side / 2, canvas.height - side));
      holder.src = shot(sx, sy, side, side, 240); holder.hidden = false;
    }
    page.cleanup();
  }

  const note = (z, el) => [state.project, z.number + ' ' + z.name, el.number + ' ' + el.title].filter(Boolean).join(' · ');
  function addToProject(id, text) {
    const x = byId.get(id); if (!x) return false;
    const p = project(), item = p.items[id];
    if (item) { if (!item.notes.includes(text)) item.notes = item.notes ? item.notes + ' | ' + text : text; }
    else p.items[id] = { quantity: 1, status: 'Shortlisted', notes: text };
    remember(x); save();
    return true;
  }
  function card(x, z, el) {
    const src = typeof image === 'function' ? image(x.image) : '', inProject = !!project().items[x.id];
    return `<div class="mb-match"><button class="mb-match-open" data-open="${escH(x.id)}" title="${escH(x.name)}">${src ? `<img src="${escH(src)}" alt="" loading="lazy">` : '<span class="mb-noimg">◇</span>'}<span>${escH(x.name)}</span></button>${el ? `<button class="mb-add${inProject ? ' added' : ''}" data-mb-add="${escH(x.id)}" data-mb-zone="${escH(z.page)}" data-mb-el="${escH(el.number)}" aria-label="Add ${escH(x.name)} to project for ${escH(z.name)}">${inProject ? '✓' : '+'}</button>` : ''}</div>`;
  }
  const label = g => g.kind === 'keyword' ? 'Keyword matches · ' + g.term : g.group + SEP + g.sub;
  function groupHtml(g, z, el) {
    const browse = g.kind !== 'keyword' && g.total ? `<button class="mb-browse" data-mb-tree="${escH('s:' + g.group + SEP + g.sub)}">See all ${g.total.toLocaleString()} ↗</button>` : '';
    return `<div class="mb-group"><div class="mb-group-head"><span class="mb-node">${escH(label(g))}</span><small>matched “${escH(g.term)}”</small>${browse}</div>${g.top.length ? `<div class="mb-strip">${g.top.map(r => card(r.x, z, el)).join('')}</div>` : '<p class="mb-none">No records in this category yet.</p>'}</div>`;
  }
  function render() {
    const s = state, total = s.zones.reduce((n, z) => n + z.elements.length, 0), matched = s.zones.reduce((n, z) => n + z.elements.filter(e => e.groups.some(g => g.top.length && g.kind !== 'keyword')).length, 0);
    q('#moodboardSummary').hidden = false;
    q('#moodboardCounts').innerHTML = `<b>${escH(s.project || s.file)}</b> · ${s.zones.length} zones · ${total} elements · ${matched} placed in a library category`;
    const fresh = (s.project || s.file.replace(/\.pdf$/i, '')) + ' · Moodboard';
    q('#moodboardProject').innerHTML = projects.map(p => `<option value="${escH(p.id)}" ${p.id === project().id ? 'selected' : ''}>${escH(p.name)}</option>`).join('') + (projects.some(p => p.name === fresh) ? '' : `<option value="__new">+ New project “${escH(fresh)}”</option>`);
    q('#moodboardProject').dataset.fresh = fresh;
    q('#moodboardJump').innerHTML = '<option value="">Jump to zone…</option>' + s.zones.map(z => `<option value="${z.page}">${escH(z.number ? z.number + ' / ' + z.name : z.name)}</option>`).join('');
    q('#moodboardSchedule').innerHTML = `<table><thead><tr><th>Zone</th><th>#</th><th>Element</th><th>Kind</th><th>Library category</th></tr></thead><tbody>${s.zones.flatMap(z => z.elements.map(el => `<tr><td>${escH(z.number ? z.number + ' ' + z.name : z.name)}</td><td>${escH(el.number)}</td><td>${escH(el.title)}</td><td>${escH(el.match.kind)}</td><td>${escH(el.groups.filter(g => g.kind !== 'keyword').map(label).join('; ') || '—')}</td></tr>`)).join('')}</tbody></table>`;
    q('#moodboardResults').innerHTML = s.zones.map(z => `<section class="mb-zone" id="mb-zone-${z.page}"><header class="mb-zone-head"><img data-mb-thumb="${z.page}" alt="Page ${z.page} of the moodboard" hidden><div><div class="eyebrow">${escH([z.floor, z.board && z.board + ' moodboard', 'page ' + z.page].filter(Boolean).join(' · ').toUpperCase())}</div><h3>${escH(z.number ? z.number + ' / ' + z.name : z.name)}</h3>${z.caption ? `<p class="mb-caption">${escH(z.caption)}</p>` : ''}<p class="mb-zone-count">${z.elements.length} elements${z.elements.some(e => e.inferred) ? ' · read from page text (no element key found)' : ''}</p></div></header>${z.elements.map(el => `<article class="mb-element"><div class="mb-element-head"><img class="mb-crop" data-mb-crop="${z.page}-${escH(el.number)}" alt="Element ${escH(el.number)} on the moodboard" hidden><span class="mb-num">${escH(el.number)}</span><div><h4>${escH(el.title)}</h4>${el.description ? `<p>${escH(el.description)}</p>` : ''}<p class="mb-tags"><span class="mb-kind">${escH(el.match.kind)}</span><span class="mb-zone-tag">Zone: ${escH(z.number ? z.number + ' ' + z.name : z.name)}</span>${el.match.materials.map(m => `<button class="mb-chip" data-mb-tree="${escH('s:' + m.group + SEP + m.sub)}">${escH(m.sub)}</button>`).join('')}</p></div></div>${el.groups.map(g => groupHtml(g, z, el)).join('') || '<p class="mb-none">An architectural idea with no library category. Model it in the project or brief it.</p>'}</article>`).join('')}${z.scenes && z.scenes.top.length ? `<div class="mb-scenes"><h4>Complete scenes for this zone</h4>${groupHtml({ kind: 'scene', group: z.scenes.group, sub: z.scenes.sub, term: z.scenes.term, total: z.scenes.total, top: z.scenes.top }, z, null)}</div>` : ''}</section>`).join('');
  }
  function exportCsv() {
    if (!state) return;
    const cell = v => { let s = String(v ?? ''); if (/^[=+\-@\t\r]/.test(s)) s = "'" + s; return '"' + s.replace(/"/g, '""') + '"'; };
    const rows = [['Project', 'Zone no', 'Zone', 'Floor', 'Board', 'Page', 'Element no', 'Element', 'Description', 'Kind', 'Library category', 'Records in category', 'Match 1 ID', 'Match 1', 'Match 2 ID', 'Match 2', 'Match 3 ID', 'Match 3', 'In project']];
    for (const z of state.zones) for (const el of z.elements) {
      const g = el.groups[0] || { top: [] }, top = g.top.slice(0, 3);
      rows.push([state.project, z.number, z.name, z.floor, z.board, z.page, el.number, el.title, el.description, el.match.kind, el.groups.filter(x => x.kind !== 'keyword').map(label).join('; '), g.kind === 'keyword' ? '' : g.total || 0,
        ...[0, 1, 2].flatMap(i => top[i] ? [top[i].x.id, top[i].x.name] : ['', '']), el.groups.flatMap(x => x.top).some(r => project().items[r.x.id]) ? 'yes' : '']);
    }
    download('\ufeff' + rows.map(r => r.map(cell).join(',')).join('\r\n'), 'text/csv;charset=utf-8', (state.project || 'Moodboard') + '_Element_Schedule_' + new Date().toISOString().slice(0, 10) + '.csv');
  }
  function addBest() {
    if (!state) return;
    let n = 0;
    for (const z of state.zones) for (const el of z.elements) { const g = el.groups.find(x => x.kind === 'object' && x.top.length); if (g && addToProject(g.top[0].x.id, note(z, el))) n++; }
    render(); toast(n + ' best matches added to ' + project().name + ', each noted with its zone');
  }

  q('#moodboardButton').addEventListener('click', () => { q('#moodboardDialog').showModal(); if (state) render(); });
  q('#closeMoodboard').addEventListener('click', () => q('#moodboardDialog').close());
  q('#moodboardFile').addEventListener('change', e => { const f = e.target.files && e.target.files[0]; if (f) readPdf(f); e.target.value = ''; });
  const drop = q('#moodboardDrop');
  drop.addEventListener('dragover', e => { e.preventDefault(); drop.classList.add('over'); });
  drop.addEventListener('dragleave', () => drop.classList.remove('over'));
  drop.addEventListener('drop', e => { e.preventDefault(); drop.classList.remove('over'); const f = e.dataTransfer.files && e.dataTransfer.files[0]; if (f) readPdf(f); });
  q('#moodboardExport').addEventListener('click', exportCsv);
  q('#studioImportPdf')?.addEventListener('click', () => {
    if (state) doc.dispatchEvent(new CustomEvent('studio-pdf-import', { detail: state }));
  });
  q('#moodboardAddAll').addEventListener('click', addBest);
  q('#moodboardProject').addEventListener('change', e => {
    if (e.target.value === '__new') { const p = newProject(e.target.dataset.fresh); projects.push(p); projectId = p.id; }
    else projectId = e.target.value;
    save(); if (typeof root.render === 'function') root.render();
    if (state) render();
    toast('Moodboard items now go to ' + project().name);
  });
  q('#moodboardJump').addEventListener('change', e => { const t = e.target.value && q('#mb-zone-' + e.target.value); if (t) t.scrollIntoView({ behavior: 'smooth', block: 'start' }); });
  q('#moodboardDialog').addEventListener('click', e => {
    const b = e.target.closest('button'); if (!b || !state) return;
    if (b.dataset.mbAdd) {
      const z = state.zones.find(z => String(z.page) === b.dataset.mbZone), el = z && z.elements.find(x => x.number === b.dataset.mbEl);
      if (z && el && addToProject(b.dataset.mbAdd, note(z, el))) { b.textContent = '✓'; b.classList.add('added'); toast('Added to ' + project().name + ' · ' + z.name); }
    }
    if (b.dataset.mbTree) {
      q('#moodboardDialog').close();
      if (q('#studioBoard')) location.hash = '#models';
      section = 'all'; for (const k of Object.keys(filters)) filters[k] = '';
      filters.tree = b.dataset.mbTree;
      populateCategories(); syncControls(); renderSections(); setView('browse');
      requestAnimationFrame(() => q('#currentSection')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
    }
  });
})(typeof self !== 'undefined' ? self : globalThis);
