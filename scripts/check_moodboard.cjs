'use strict';
// Self-tests for the browser moodboard reader (dist/moodboard.js): page parsing, element placement, zone context.
// The fixture is synthetic: no client moodboard content is kept in this repository.
const assert = require('assert');
const M = require('../dist/moodboard.js');

const W = 1190, H = 842, it = (str, x, y, h = 8) => ({ str, x, y, w: str.length * 4.5, h });
function board(num, zone, kind, floor, elements, extra = []) {
  const items = [it('S T U _ 9 0 1', 28, 91, 7), it(kind.toUpperCase(), 58, 800, 30), it('MOODBOARD', 58, 649, 17), it(String(num).padStart(2, '0'), 34, 816, 20), it(`${String(num).padStart(2, '0')} / ${zone.toUpperCase()}`, 92, 38, 17)];
  elements.forEach(([t], i) => items.push(it(String(i + 1).padStart(2, '0'), 300 + i * 60, 200 + i * 40)));
  items.push(it('MATERIAL + ELEMENT KEY', 872, 294, 9));
  elements.forEach(([t, d], i) => { const y = 327 + i * 35; items.push(it(String(i + 1).padStart(2, '0'), 879, y), it(t, 905, y - 2, 9.5), it(d, 905, y + 15, 8.2)); });
  items.push(it(`${floor.toUpperCase()} / ZONE LOCATION`, 873, 544), it('ZONE CLOSE-UP / NOT TO SCALE', 873, 700), ...extra);
  return { num, width: W, height: H, items };
}
const pages = [
  board(1, 'Entrance hall', 'Interior', 'Ground floor', [
    ['Oak console + bench', 'Slender joinery and cream upholstery.'],
    ['Light oak', 'Warm timber in furniture and stair.'],
    ['Rectangular uplights', 'Small bronze sconces wash the walls.'],
    ['Architectural character', 'Cream arches and a timber art wall.'],
    ['Pocket access', 'Pale sliding leaf in oak frame.'],
    ['Repeated arches', 'Soft cream corridor rhythm.'],
  ], [it('CHEVRON OAK / MARBLE BORDER / WARM UPLIGHT', 315, 746)]),
  board(2, 'Kitchen', 'Interior', 'Ground floor', [
    ['Sink + fittings', 'Steel basin and satin mixer.'],
    ['Natural wood', 'Warm oak cabinetry and floor tone.'],
    ['Low tables + pouf', 'Round timber tables and a woven pouf.'],
  ]),
  board(3, 'Pool deck', 'Garden', 'Ground floor', [['Pool coping', 'Pale stone at the water edge.'], ['In-water loungers', 'Two loungers on the ledge.']]),
  { num: 4, width: W, height: H, items: [it('Contents', 90, 60, 20)] },
];

const doc = M.parseDocument(pages);
const results = [];
const check = (name, fn) => { try { fn(); results.push(['ok  ', name]); } catch (e) { results.push(['FAIL', name + ' — ' + e.message]); } };
const [z1, z2, z3] = doc.zones, el = (z, n) => z.elements[n - 1].match;
const subs = m => m.objects.map(o => o.sub);

check('project code from letter-spaced header', () => assert.strictEqual(doc.project, 'STU_901'));
check('pages without an element key are skipped', () => assert.strictEqual(doc.zones.length, 3));
check('zone number, name, floor and board', () => assert.deepStrictEqual([z1.number, z1.name, z1.floor, z1.board], ['01', 'Entrance Hall', 'Ground Floor', 'Interior']));
check('six key elements read in order with descriptions', () => assert.deepStrictEqual(z1.elements.map(e => e.title), ['Oak console + bench', 'Light oak', 'Rectangular uplights', 'Architectural character', 'Pocket access', 'Repeated arches']) || assert.ok(z1.elements[0].description.startsWith('Slender')));
check('collage markers found for every element', () => assert.strictEqual(Object.keys(z1.markers).length, 6));
check('caption read', () => assert.strictEqual(z1.caption, 'Chevron Oak / Marble Border / Warm Uplight'));
check('"Oak console + bench" → console and bench', () => assert.deepStrictEqual(subs(el(z1, 1)), ['Consoles', 'Other soft seating']));
check('"Light oak" is a wood finish, not a lamp', () => { assert.strictEqual(el(z1, 2).kind, 'Material / finish'); assert.strictEqual(el(z1, 2).materials[0].sub, 'Wood'); });
check('"uplights" → wall lights', () => assert.deepStrictEqual(subs(el(z1, 3)), ['Wall lights']));
check('"Architectural character" is not a person', () => assert.ok(!subs(el(z1, 4)).includes('People & characters')));
check('"sliding leaf in oak frame" → a door, not wall art', () => assert.deepStrictEqual(subs(el(z1, 5)), ['Doors']));
check('arches stay an architectural idea', () => assert.strictEqual(el(z1, 6).kind, 'Architectural idea'));
check('kitchen zone: sink and fittings → kitchen sink and faucet', () => assert.deepStrictEqual(subs(el(z2, 1)), ['Sinks', 'Kitchen faucets']));
check('"Natural wood" → wood finish with kitchen units as extra', () => { assert.strictEqual(el(z2, 2).kind, 'Material / finish'); assert.ok(el(z2, 2).extra.some(o => o.sub === 'Kitchen sets')); });
check('"Low tables + pouf" → tables and pouf', () => assert.deepStrictEqual(subs(el(z2, 3)), ['Tables', 'Other soft seating']));
check('garden board → exterior scenes', () => assert.strictEqual(z3.scene.group, 'Exterior scenes'));
check('pool coping and loungers placed outdoors', () => { assert.deepStrictEqual(subs(el(z3, 1)), ['Landscape & paving']); assert.deepStrictEqual(subs(el(z3, 2)), ['Outdoor furniture']); });
check('interior zone scene from its name', () => assert.strictEqual(z2.scene.sub, 'Kitchens & dining'));

// Matching against a small synthetic library.
const lib = [
  { id: 'a', name: 'Oak Console Table', _group: 'Furniture', _tsub: 'Consoles', _section: 'model', _search: 'oak console table wood' },
  { id: 'b', name: 'Black Metal Console', _group: 'Furniture', _tsub: 'Consoles', _section: 'model', _search: 'black metal console' },
  { id: 'c', name: 'Cream Boucle Bench', _group: 'Furniture', _tsub: 'Other soft seating', _section: 'model', _search: 'cream boucle bench' },
  { id: 'd', name: 'Cream Arched Wardrobe', _group: 'Furniture', _tsub: 'Wardrobes & cabinets', _section: 'model', _search: 'cream arched wardrobe' },
];
check('ranking prefers the moodboard\'s own words', () => { const g = M.matchesFor(lib, z1.elements[0]); assert.strictEqual(g[0].top[0].x.id, 'a'); assert.strictEqual(g[1].top[0].x.id, 'c'); });
check('architectural idea falls back to whole-word title keywords', () => { const g = M.matchesFor(lib, z1.elements[5]); assert.strictEqual(g[0].kind, 'keyword'); assert.strictEqual(g[0].top[0].x.id, 'd'); });

// Published visual index (image search): every shard matches its manifest.
const visualDir = require('path').join(__dirname, '..', 'dist', 'visual'), fs = require('fs');
if (fs.existsSync(require('path').join(visualDir, 'manifest.json'))) {
  const vm = JSON.parse(fs.readFileSync(require('path').join(visualDir, 'manifest.json'), 'utf8'));
  check('visual index shards match the manifest', () => {
    let total = 0;
    for (const s of vm.shards) {
      const bytes = fs.readFileSync(require('path').join(visualDir, s.vectors)), ids = JSON.parse(fs.readFileSync(require('path').join(visualDir, s.ids), 'utf8'));
      assert.strictEqual(ids.length, s.count, s.ids);
      assert.strictEqual(bytes.length, s.count * vm.dims, s.vectors);
      assert.strictEqual(require('crypto').createHash('sha256').update(bytes).digest('hex'), s.sha256, s.vectors);
      total += s.count;
    }
    assert.strictEqual(total, vm.count);
    assert.strictEqual(fs.statSync(require('path').join(visualDir, vm.projection)).size, 512 * vm.dims * 4);
    assert.strictEqual(Buffer.from(vm.mean, 'base64').length, 512 * 4);
    assert.ok(fs.existsSync(require('path').join(__dirname, '..', 'dist', 'vendor', 'models', vm.model)), 'model file present');
  });
}

for (const [s, n] of results) console.log(s, n);
const failed = results.filter(r => r[0] === 'FAIL').length;
console.log(failed ? failed + ' moodboard test(s) failed' : results.length + ' moodboard tests passed (rules ' + M.rulesVersion + ')');
process.exit(failed ? 1 : 0);
