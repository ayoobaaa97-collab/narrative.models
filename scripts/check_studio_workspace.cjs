const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const { randomUUID } = require('node:crypto');
const root = path.join(__dirname, '..', 'dist');
const src = fs.readFileSync(path.join(root, 'moodboard-studio.js'), 'utf8');
const markup = fs.readFileSync(path.join(root, 'index.html'), 'utf8');
const taxonomy = require(path.join(root, 'moodboard.js'));

function simulate(seed) {
  const nodes = new Map(), handlers = {}, downloads = [], writes = [];
  const node = selector => {
    if (!nodes.has(selector)) {
      const listeners = {};
      nodes.set(selector, {
        hidden: false, value: '', innerHTML: '', style: {}, listeners, dataset: {}, isConnected: true,
        classList: { add() {} }, after() {}, close() { this.closed = true; }, focus() {}, scrollIntoView() {},
        removeAttribute() {}, setAttribute() {}, click() {},
        dispatchEvent(event) { listeners[event.type]?.({ ...event, target: this }); },
        addEventListener(type, listener) {
          const previous = listeners[type];
          listeners[type] = event => { previous?.(event); listener(event); };
        }
      });
    }
    return nodes.get(selector);
  };
  const stored = structuredClone(seed);
  const database = {
    transaction(_store, mode) {
      const tx = {};
      tx.objectStore = () => ({
        get() { const request = { result: stored }; queueMicrotask(() => request.onsuccess()); return request; },
        put(value) { writes.push(value); queueMicrotask(() => tx.oncomplete()); }
      });
      return tx;
    }
  };
  const catalogueAsset = { id: 'chair-1', name: 'Oak chair', image: 'images/chair.webp', source: 'https://example.com/chair' };
  const projects = [];
  const context = {
    document: {
      querySelector: node, createElement: () => node('handoff'),
      addEventListener: (type, listener) => { handlers[type] = listener; }
    },
    indexedDB: { open() { const request = { result: database }; queueMicrotask(() => request.onsuccess()); return request; } },
    window: { NarrativeMoodboard: taxonomy, addEventListener() {} },
    location: { hash: '#moodboard' },
    crypto: { randomUUID },
    Event: class { constructor(type) { this.type = type; } },
    FormData: class { constructor(form) { this.values = form.values; } get(key) { return this.values[key]; } },
    FileReader: class {
      async readAsDataURL(blob) {
        this.result = 'data:' + blob.type + ';base64,' + Buffer.from(await blob.arrayBuffer()).toString('base64');
        this.onload();
      }
    },
    structuredClone, setTimeout, URL, fetch,
    esc: value => String(value ?? '').replace(/[<>&"']/g, char => ({ '<': '&lt;', '>': '&gt;', '&': '&amp;', '"': '&quot;', "'": '&#39;' }[char])),
    image: value => typeof value === 'string' && value.startsWith('images/') ? value : '',
    url: value => typeof value === 'string' && value.startsWith('https://') ? value : '',
    download: (content, type, name) => downloads.push({ content, type, name }),
    data: [catalogueAsset], active: catalogueAsset, projects, projectId: '', section: '',
    newProject: name => ({ id: randomUUID(), name, items: {} }),
    libraryLoading: false, populateCategories() {}, renderSections() {}, setView() {}, remember() {}, save() {}, toast() {}
  };
  vm.runInNewContext(src, context);
  return { node, handlers, downloads, writes, projects, context };
}

const settle = () => new Promise(resolve => setImmediate(resolve));
const event = target => ({ target, preventDefault() {} });

async function run() {
  assert.match(markup, /href="#models"[^>]*>Models</);
  assert.match(markup, /href="#moodboard"[^>]*>Moodboard</);
  assert.match(markup, /id="studioImportPdf"/);
  const first = simulate();
  await settle();
  const { node, handlers, writes, downloads, projects, context } = first;
  assert.equal(node('#workspace').hidden, true);
  assert.equal(node('#studioBoard').hidden, false);
  const submit = node('#studioBoard').listeners.submit;
  submit(event({ id: 'studioCreateProject', values: { name: 'Test villa' }, reset() {} }));
  submit(event({ id: 'studioCreateRoom', values: { title: 'Foyer', floor: 'Ground floor' }, reset() {} }));
  assert.match(node('#studioRooms').innerHTML, /Ground floor.*Foyer/);
  const image = new Blob(['dummy-image'], { type: 'image/png' });
  Object.defineProperty(image, 'name', { value: 'collage.png' });
  const editor = node('#studioEditor');
  editor.listeners.change(event({ type: 'file', dataset: { studio: 'layer' }, files: [image] }));
  assert.match(editor.innerHTML, /collage\.png/);

  function act(action, element = '') {
    editor.listeners.click(event({ closest(selector) {
      if (selector === 'button[data-studio]') return {
        dataset: { studio: action },
        closest: target => target === '[data-element]' && element ? { dataset: { element } } : null
      };
      return null;
    } }));
  }
  act('add-element');
  await settle();
  const room = writes.at(-1).boards[0].rooms[0];
  const element = room.elements[0].id;
  editor.listeners.change(event({
    dataset: { field: 'title' }, value: 'Oak chair',
    closest: () => ({ dataset: { element } })
  }));
  act('find-element', element);
  assert.equal(context.location.hash, '#models');
  assert.equal(node('#workspace').hidden, false);
  assert.equal(node('#search').value, 'Oak chair');
  assert.match(node('handoff').innerHTML, /Test villa.*Foyer.*Oak chair/);
  node('#studioAddModel').listeners.click();
  await settle();
  assert.match(editor.innerHTML, /https:\/\/example\.com\/chair/);
  assert.equal(projects[0].items['chair-1'].notes, '01 / Foyer · 1 / Oak chair');

  act('gallery');
  act('backup');
  await settle();
  assert.equal(downloads.length, 2);
  const gallery = downloads.find(item => item.name.endsWith('-gallery.html'));
  const backup = downloads.find(item => item.name.endsWith('-board.json'));
  assert.match(gallery.content, /data:image\/png;base64,/);
  assert.match(gallery.content, /size:A3 landscape/);
  assert.match(gallery.content, /href="#room-01"/);

  const reloaded = simulate(writes.at(-1));
  await settle();
  assert.match(reloaded.node('#studioEditor').innerHTML, /https:\/\/example\.com\/chair/);
  const restore = reloaded.node('#studioRestore').listeners.change;
  restore(event({ value: 'backup.json', files: [new Blob([backup.content])] }));
  await settle();
  assert.equal(reloaded.writes.at(-1).boards.length, 2);
  assert.match(reloaded.node('#studioStatus').textContent, /Restored a separate copy/);

  handlers['studio-pdf-import']({ detail: {
    project: 'Test PDF', file: 'test.pdf', zones: [
      { name: 'Dining', floor: 'First floor', elements: [{ title: 'Dining chair', number: '04' }] }
    ]
  } });
  await settle();
  assert.match(node('#studioRooms').innerHTML, /First floor.*Dining/);
  assert.match(editor.innerHTML, /Dining chair/);
  assert.equal(writes.at(-1).boards[1].rooms[0].elements[0].number, 4);
  console.log('Studio navigation, room editing, catalogue handoff, model linking, persistence, exports and PDF-to-board import passed.');
}

run().catch(error => { console.error(error); process.exitCode = 1; });
