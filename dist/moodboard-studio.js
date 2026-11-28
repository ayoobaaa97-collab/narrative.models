(() => {
  'use strict';

  const board = document.querySelector('#studioBoard');
  if (!board) return;
  const q = selector => document.querySelector(selector);
  const id = () => crypto.randomUUID();
  const status = message => { q('#studioStatus').textContent = message; };
  const roomList = q('#studioRooms');
  const editor = q('#studioEditor');
  const switcher = q('#studioProject');
  const db = new Promise((resolve, reject) => {
    const request = indexedDB.open('narrative-moodboard-studio', 1);
    request.onupgradeneeded = () => request.result.createObjectStore('boards');
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });
  let workspace = { version: 1, boards: [], projectId: '' };
  let urls = [];
  let markerId = '';
  let markingPlan = false;
  let handoff = null;
  let suggestionRequest = 0;
  let ready = false;
  const current = () => workspace.boards.find(p => p.id === workspace.projectId);
  const room = () => current()?.rooms.find(r => r.id === current().roomId);
  const option = (value, label, selected = false) =>
    '<option value="' + esc(value) + '"' + (selected ? ' selected' : '') + '>' + esc(label) + '</option>';
  const button = (label, action, css = 'outline-button') =>
    '<button type="button" class="' + css + '" data-studio="' + action + '">' + label + '</button>';
  const sourceUrl = input => url(input);
  const allowedTypes = ['image/png', 'image/jpeg', 'image/webp', 'image/avif'];
  const position = (value, fallback, max = 100) => Number.isFinite(value) ? Math.max(0, Math.min(max, value)) : fallback;
  const imageInput = (label, action, multiple = false) =>
    '<label class="studio-file">' + label + '<input type="file" accept="image/png,image/jpeg,image/webp,image/avif" data-studio="' + action + '"' + (multiple ? ' multiple' : '') + '></label>';

  const areaLinks = () => ['models', 'moodboard', 'sketchup', 'max', 'revit'].map(name => q('#' + name + 'AreaLink'));
  function setArea(moveFocus = false) {
    const name = location.hash.slice(1);
    const showBoard = name === 'moodboard';
    const production = ['sketchup', 'max', 'revit'].includes(name);
    const catalogue = !showBoard && !production;
    board.hidden = !showBoard;
    q('#studioProduction').hidden = !production;
    q('#workspace').hidden = !catalogue;
    for (const selector of ['.site-header .type-nav', '.site-header .search', '.site-header .header-actions', '.utility-links']) q(selector).hidden = !catalogue;
    const target = production ? '#studioProduction' : showBoard ? '#studioBoard' : '#workspace';
    q('#studioSkip').href = target;
    for (const link of areaLinks()) link.removeAttribute('aria-current');
    q('#' + (production ? name : showBoard ? 'moodboard' : 'models') + 'AreaLink').setAttribute('aria-current', 'page');
    if (production) window.NarrativeProduction?.render();
    if (moveFocus) q(target).focus({ preventScroll: true });
  }

  async function saveBoard() {
    const value = structuredClone(workspace);
    try {
      const storage = await db;
      const tx = storage.transaction('boards', 'readwrite');
      tx.objectStore('boards').put(value, 'workspace');
      await new Promise((resolve, reject) => {
        tx.oncomplete = resolve;
        tx.onabort = () => reject(tx.error);
      });
    } catch {
      status('Browser storage is unavailable. Download a board backup before closing this tab.');
    }
  }

  function makeProject(name) {
    const project = { id: id(), name, roomId: '', rooms: [] };
    workspace.boards.push(project);
    workspace.projectId = project.id;
    return project;
  }

  function makeRoom(title, floor) {
    return { id: id(), title, floor, brief: '', notes: '', layers: [], references: [], elements: [], location: null, detail: null, highlight: null };
  }

  function addRoom(project, model) {
    project.rooms.push(model);
    project.roomId = model.id;
    return model;
  }

  function makeElement(title, description = '', number = null) {
    return { id: id(), title, description, number, marker: null, model: null };
  }

  function sheetNumber(project, model) {
    return String(project.rooms.indexOf(model) + 1).padStart(2, '0');
  }

  function localUrl(asset) {
    if (!asset) return '';
    if (!asset.file) return image(asset.preview);
    const link = URL.createObjectURL(asset.file);
    urls.push(link);
    return link;
  }

  function imageMarkup(asset, getUrl, className = '') {
    const src = getUrl(asset);
    return src ? '<img class="' + className + '" src="' + esc(src) + '" alt="' + esc(asset.name) + '">' : '';
  }

  function collage(model, getUrl) {
    const layers = model.layers.map(layer => {
      const styles = 'left:' + position(layer.x, 0) + '%;top:' + position(layer.y, 0) + '%;width:' + position(layer.width, 50) + '%';
      return '<div class="studio-layer" style="' + styles + '">' + imageMarkup(layer, getUrl) + '</div>';
    }).join('');
    const markers = model.elements.filter(el => el.marker).map(el =>
      '<span class="studio-marker" style="left:' + position(el.marker.x, 50) + '%;top:' + position(el.marker.y, 50) + '%">' + esc(el.number) + '</span>'
    ).join('');
    return layers + markers;
  }

  function planImage(asset, getUrl, point) {
    const photo = imageMarkup(asset, getUrl);
    if (!photo) return '';
    const pin = point ? '<span class="studio-plan-point" style="left:' + position(point.x, 50) +
      '%;top:' + position(point.y, 50) + '%" aria-label="Room location"></span>' : '';
    return '<span class="studio-plan-image">' + photo + pin + '</span>';
  }

  function roomNavigation(project, selected) {
    const floors = [...new Set(project.rooms.map(model => model.floor))];
    return floors.map(floor => '<p class="studio-floor">' + esc(floor) + '</p>' +
      project.rooms.filter(model => model.floor === floor).map(model =>
        '<button type="button" data-room="' + esc(model.id) + '"' + (model === selected ? ' aria-current="true"' : '') +
        '><span>' + sheetNumber(project, model) + '</span>' + esc(model.title) + '</button>'
      ).join('')
    ).join('');
  }

  function modelLink(model) {
    if (!model) return '';
    const source = sourceUrl(model.source);
    return '<p class="studio-model">' + (source ? '<a href="' + esc(source) + '" target="_blank" rel="noopener noreferrer">' : '<span>') +
      esc(model.name) + (source ? '</a>' : '</span>') + ' <small>Catalogue selection</small></p>';
  }

  function elementEditor(model) {
    return model.elements.map(el => '<article class="studio-element" data-element="' + esc(el.id) + '">' +
      '<span class="studio-number">' + esc(el.number) + '</span><div>' +
      '<label>Element <input data-field="title" maxlength="120" value="' + esc(el.title) + '"></label>' +
      '<label>Finish or description <textarea data-field="description" rows="2" maxlength="400">' + esc(el.description) + '</textarea></label>' +
      modelLink(el.model) + '<div class="studio-actions">' + button('Find models', 'find-element') +
      button(el.marker ? 'Move marker' : 'Place marker', 'marker') +
      (el.marker ? button('Clear marker', 'clear-marker', 'quiet-button') : '') +
      (el.model ? button('Unlink model', 'unlink-model', 'quiet-button') : '') +
      button('Remove element', 'remove-element', 'quiet-button') + '</div>' +
      '<details><summary>Marker position</summary><div class="studio-room-fields">' +
      pointField('marker', 'x', 'Left', el.marker) + pointField('marker', 'y', 'Top', el.marker) +
      '</div></details></div></article>'
    ).join('');
  }

  function pointField(target, coordinate, label, point) {
    return '<label>' + label + ' % <input type="number" min="0" max="100" data-point="' + target +
      '" data-coordinate="' + coordinate + '" value="' + (point ? Math.round(position(point[coordinate], 50)) : '') + '"></label>';
  }

  function layerEditor(model) {
    return model.layers.map(layer => '<details data-layer="' + esc(layer.id) + '"><summary>' + esc(layer.name) + '</summary>' +
      '<div class="studio-layer-fields">' + [['x', 'Left'], ['y', 'Top'], ['width', 'Width']].map(([key, label]) =>
        '<label>' + label + ' % <input type="number" min="' + (key === 'width' ? '5' : '0') +
        '" max="100" value="' + position(layer[key], key === 'width' ? 50 : 0) + '" data-layer-field="' + key + '"></label>'
      ).join('') + '</div><div class="studio-actions">' + button('Bring forward', 'layer-up') + button('Send backward', 'layer-down') +
      button('Remove image', 'remove-layer', 'quiet-button') + '</div></details>'
    ).join('');
  }

  function references(model) {
    return model.references.map(ref => {
      const source = sourceUrl(ref.source);
      return '<figure data-reference="' + esc(ref.id) + '">' + imageMarkup(ref, localUrl) +
        '<figcaption>' + (source ? '<a href="' + esc(source) + '" target="_blank" rel="noopener noreferrer">' + esc(ref.name) + '</a>' : esc(ref.name)) +
        button('Remove', 'remove-reference', 'quiet-button') + '</figcaption></figure>';
    }).join('');
  }

  function renderBoard() {
    window.NarrativeProduction?.render();
    const oldUrls = urls;
    urls = [];
    oldUrls.forEach(link => URL.revokeObjectURL(link));
    const p = current();
    const r = room();
    switcher.innerHTML = option('', 'Choose a project') + workspace.boards.map(entry =>
      option(entry.id, entry.name, entry === p)).join('');
    q('#studioNewRoom').disabled = !p;
    roomList.innerHTML = p ? roomNavigation(p, r) : '';
    if (!r) {
      editor.innerHTML = '<div class="studio-empty"><h2>' + (p ? 'Add the first room' : 'Start a moodboard project') +
        '</h2><p>' + (p ? 'Use the room label and floor from your plan.' : 'Create a project, restore a backup, or start from an existing moodboard PDF.') + '</p></div>';
      return;
    }
    editor.innerHTML =
      '<div class="studio-editor-head"><div><p>' + esc(p.name) + '</p><h2>' + sheetNumber(p, r) + ' / ' + esc(r.title) + '</h2></div>' +
      '<div class="studio-actions">' + button('Send board to Models', 'send-models', 'dark-button') +
      button('Print / save A3 PDF', 'print') + button('Download web gallery', 'gallery') + button('Board backup', 'backup') + '</div></div>' +
      '<div class="studio-editor-grid"><div class="studio-visual"><section><h3>Collage</h3>' +
      '<div id="studioCanvas" class="studio-canvas" role="group" aria-label="Room collage">' +
      (r.layers.length ? collage(r, localUrl) : '<p>Add an image to start the collage.</p>') + '</div>' +
      '<div class="studio-actions">' + imageInput('Add collage images', 'layer', true) + '</div>' +
      '<div class="studio-layer-settings">' + layerEditor(r) + '</div></section>' +
      '<section><h3>References</h3><div class="studio-reference-list">' + references(r) + '</div>' +
      imageInput('Add reference images', 'reference', true) +
      '<form id="studioReferenceForm" class="studio-inline-form"><label>Reference label <input name="name" required maxlength="120"></label>' +
      '<label>Source URL <input name="source" type="url" required placeholder="https://"></label><button class="outline-button">Add link</button></form></section>' +
      '<section><h3>Plans</h3><div class="studio-plans">' +
      '<div><h4>Floor location plan</h4><div id="studioLocation">' + planImage(r.location, localUrl, r.highlight) + '</div>' +
      imageInput(r.location ? 'Replace floor plan' : 'Add floor plan', 'location') +
      (r.location ? button(r.highlight ? 'Move room highlight' : 'Mark room location', 'highlight') : '') +
      (r.location ? '<details><summary>Room highlight position</summary><div class="studio-room-fields">' +
        pointField('highlight', 'x', 'Left', r.highlight) + pointField('highlight', 'y', 'Top', r.highlight) + '</div></details>' : '') +
      '</div><div><h4>Zone close-up</h4>' + planImage(r.detail, localUrl) +
      imageInput(r.detail ? 'Replace zone plan' : 'Add zone plan', 'detail') + '</div></div></section></div>' +
      '<div class="studio-spec"><section><h3>Room register</h3><div class="studio-room-fields"><label>Plan room label <input data-room-field="title" maxlength="120" value="' + esc(r.title) +
      '"></label><label>Floor <input data-room-field="floor" maxlength="80" value="' + esc(r.floor) + '"></label></div>' +
      '<label>Client direction <textarea data-room-field="brief" rows="2" maxlength="700">' + esc(r.brief) +
      '</textarea></label><label>Design notes <textarea data-room-field="notes" rows="2" maxlength="700">' + esc(r.notes) + '</textarea></label></section>' +
      '<section><div class="studio-room-header"><h3>Numbered element key</h3>' + button('Add element', 'add-element', 'quiet-button') +
      '</div>' + (r.elements.length ? elementEditor(r) : '<p>Add finishes, furniture, lighting, or other design elements.</p>') + '</section></div></div>';
  }

  const handoffPanel = document.createElement('section');
  handoffPanel.className = 'studio-handoff wrap';
  handoffPanel.hidden = true;
  handoffPanel.setAttribute('aria-label', 'Moodboard model search');
  q('#hero').after(handoffPanel);

  function renderHandoff() {
    const p = workspace.boards.find(item => item.id === handoff?.projectId);
    const r = p?.rooms.find(item => item.id === handoff.roomId);
    handoffPanel.hidden = !r;
    if (!r) return;
    handoffPanel.innerHTML = '<div><strong>' + esc(p.name) + '</strong><a href="#moodboard">Back to moodboard</a></div>' +
      '<label>Search by room <select id="studioSearchRoom">' + p.rooms.map(item =>
        option(item.id, sheetNumber(p, item) + ' / ' + item.title, item === r)).join('') + '</select></label>' +
      '<label>Search by element <select id="studioSearchElement">' + option('', 'Choose an element') + r.elements.map(el =>
        option(el.id, el.number + ' / ' + el.title, el.id === handoff.elementId)).join('') + '</select></label>' +
      '<button type="button" id="studioLeaveSearch" class="quiet-button">Clear board search</button>' +
      '<p id="studioSuggestionStatus" role="status" hidden></p><div class="studio-suggestions" id="studioSuggestions" hidden></div>';
  }

  function runModelSearch(query) {
    const search = q('#search');
    section = 'all';
    populateCategories();
    renderSections();
    q('#reset').click();
    setView('browse');
    search.value = query;
    search.dispatchEvent(new Event('input', { bubbles: true }));
  }

  function suggestModels(r, el) {
    const result = ++suggestionRequest;
    const holder = q('#studioSuggestions');
    const message = q('#studioSuggestionStatus');
    if (!holder || !message) return;
    holder.hidden = true;
    message.hidden = !el?.title;
    if (!el?.title) return;
    const deadline = Date.now() + 60000;
    function check() {
      if (result !== suggestionRequest || !holder.isConnected) return;
      if (libraryLoading && Date.now() < deadline) {
        message.textContent = 'Loading the catalogue for suggested matches.';
        setTimeout(check, 400);
        return;
      }
      const reader = window.NarrativeMoodboard;
      const subject = { title: el.title, description: el.description };
      subject.match = reader.classifyElement(subject, { name: r.title });
      const matches = reader.matchesFor(data, subject, { imageOk: asset => !!image(asset.image), limit: 4 });
      const records = new Map();
      for (const group of matches) for (const entry of group.top) records.set(entry.x.id, entry.x);
      message.textContent = records.size ? 'Suggested matches from the element key' : 'No suggestions. Refine the search or browse the catalogue below.';
      holder.innerHTML = [...records.values()].slice(0, 8).map(asset => {
        const preview = image(asset.image);
        return '<button type="button" class="studio-suggestion" data-open="' + esc(asset.id) + '">' +
          (preview ? '<img src="' + esc(preview) + '" alt="" loading="lazy">' : '') + esc(asset.name) + '</button>';
      }).join('');
      holder.hidden = !records.size;
    }
    check();
  }

  function sendToModels(element) {
    const p = current(), r = room();
    handoff = { projectId: p.id, roomId: r.id, elementId: element?.id || '' };
    location.hash = '#models';
    setArea();
    renderHandoff();
    runModelSearch(element?.title || '');
    suggestModels(r, element);
    handoffPanel.scrollIntoView({ block: 'start' });
    (element ? q('#search') : q('#studioSearchElement')).focus({ preventScroll: true });
  }

  function changeSearch(event) {
    const p = workspace.boards.find(item => item.id === handoff?.projectId);
    if (!p) return;
    const roomChange = event.target.id === 'studioSearchRoom';
    if (roomChange) {
      handoff.roomId = event.target.value;
      handoff.elementId = '';
      renderHandoff();
      q('#studioSearchRoom').focus();
    } else {
      handoff.elementId = event.target.value;
    }
    const r = p.rooms.find(item => item.id === handoff.roomId);
    workspace.projectId = p.id;
    p.roomId = r.id;
    if (roomChange) refresh();
    const element = r.elements.find(el => el.id === handoff.elementId);
    runModelSearch(element?.title || '');
    suggestModels(r, element);
  }

  function addCatalogueModel(asset) {
    const p = workspace.boards.find(item => item.id === handoff?.projectId) || current();
    const r = p?.rooms.find(item => item.id === (handoff?.roomId || p.roomId));
    if (!r) {
      q('#details').close();
      location.hash = '#moodboard';
      status('Create a project and room before adding a model.');
      return;
    }
    let el = r.elements.find(item => item.id === handoff?.elementId);
    if (!el) {
      el = makeElement(asset.name, '', nextElement(r));
      r.elements.push(el);
    }
    const record = { id: asset.id, name: asset.name, source: sourceUrl(asset.source), preview: image(asset.image) };
    el.model = record;
    workspace.projectId = p.id;
    p.roomId = r.id;
    const catalogueProject = projects.find(item => item.id === p.catalogueId) || newProject(p.name);
    if (!projects.includes(catalogueProject)) projects.push(catalogueProject);
    p.catalogueId = catalogueProject.id;
    const item = catalogueProject.items[asset.id] ??= { quantity: 1, status: 'Shortlisted', notes: '' };
    const note = sheetNumber(p, r) + ' / ' + r.title + ' · ' + el.number + ' / ' + el.title;
    if (!item.notes.split('\n').includes(note)) item.notes = [item.notes, note].filter(Boolean).join('\n');
    projectId = catalogueProject.id;
    remember(asset);
    save();
    saveBoard();
    renderBoard();
    q('#details').close();
    toast('Added to ' + p.name + ' / ' + r.title);
  }

  function nextElement(r) {
    return Math.max(0, ...r.elements.map(el => el.number)) + 1;
  }

  function importPdf(result) {
    if (!ready) return;
    const p = makeProject(result.project || result.file.replace(/\.pdf$/i, ''));
    for (const zone of result.zones) {
      const r = makeRoom(zone.name, zone.floor || 'Unassigned floor');
      r.notes = zone.caption || '';
      for (const el of zone.elements) {
        const number = Number(el.number);
        r.elements.push(makeElement(el.title, el.description || '', number > 0 && !r.elements.some(item => item.number === number) ? number : nextElement(r)));
      }
      addRoom(p, r);
    }
    p.roomId = p.rooms[0]?.id || '';
    markerId = '';
    markingPlan = false;
    q('#moodboardDialog').close();
    refresh('Imported ' + p.rooms.length + ' room keys. Add collage and plan images in the room editor.');
  }

  function refresh(message = '') {
    renderBoard();
    status(message);
    saveBoard();
  }

  function writeForm(event) {
    const type = event.target.id;
    if (!['studioCreateProject', 'studioCreateRoom', 'studioReferenceForm'].includes(type)) return;
    event.preventDefault();
    const values = new FormData(event.target);
    const get = key => String(values.get(key) || '').trim();
    if (type === 'studioCreateProject' && get('name')) {
      makeProject(get('name'));
    } else if (type === 'studioCreateRoom' && get('title') && get('floor')) {
      addRoom(current(), makeRoom(get('title'), get('floor')));
    } else if (type === 'studioReferenceForm' && get('name') && sourceUrl(get('source'))) {
      room().references.push({ id: id(), name: get('name'), source: sourceUrl(get('source')) });
    } else {
      status('Enter the requested labels and use an HTTPS source link for references.');
      return;
    }
    event.target.reset();
    if (type !== 'studioReferenceForm') event.target.hidden = true;
    refresh();
  }

  function updateField(event) {
    const input = event.target;
    const r = room();
    if (!r) return;
    if (input.dataset.roomField) {
      const key = input.dataset.roomField;
      const value = input.value.trim();
      if (value || key === 'notes' || key === 'brief') r[key] = value;
      else input.value = r[key];
      if (key === 'title' || key === 'floor') {
        roomList.innerHTML = roomNavigation(current(), r);
        q('.studio-editor-head h2').textContent = sheetNumber(current(), r) + ' / ' + r.title;
      }
    } else if (input.dataset.field) {
      const el = r.elements.find(item => item.id === input.closest('[data-element]').dataset.element);
      el[input.dataset.field] = input.value.trim();
    } else if (input.dataset.point) {
      if (!Number.isFinite(input.valueAsNumber)) return;
      const owner = input.dataset.point === 'marker' ?
        r.elements.find(item => item.id === input.closest('[data-element]').dataset.element) : r;
      const key = input.dataset.point;
      owner[key] ??= { x: 50, y: 50 };
      owner[key][input.dataset.coordinate] = position(input.valueAsNumber, 50);
      input.value = owner[key][input.dataset.coordinate];
      if (key === 'marker') q('#studioCanvas').innerHTML = collage(r, localUrl);
      else q('#studioLocation').innerHTML = planImage(r.location, localUrl, r.highlight);
    } else if (input.dataset.layerField) {
      const layer = r.layers.find(item => item.id === input.closest('[data-layer]').dataset.layer);
      const key = input.dataset.layerField;
      layer[key] = Math.max(key === 'width' ? 5 : 0, position(input.valueAsNumber, layer[key]));
      input.value = layer[key];
      q('#studioCanvas').innerHTML = collage(r, localUrl);
    } else return;
    saveBoard();
  }

  function addImages(input) {
    const r = room();
    if (!r) return;
    const type = input.dataset.studio;
    const supplied = input.files.length;
    const files = [...input.files].filter(file => allowedTypes.includes(file.type) && file.size <= 30 * 1024 * 1024);
    if (!files.length) {
      status('Choose a PNG, JPEG, WebP, or AVIF image up to 30 MB.');
      return;
    }
    const assets = files.map(file => ({ id: id(), file, name: file.name }));
    if (type === 'layer') {
      for (const asset of assets) {
        const offset = Math.min(r.layers.length * 8, 40);
        r.layers.push({ ...asset, x: offset, y: offset, width: r.layers.length ? 52 : 100 });
      }
    } else if (type === 'reference') {
      r.references.push(...assets);
    } else {
      r[type] = assets[0];
      if (type === 'location') r.highlight = null;
    }
    refresh(files.length < supplied ? 'Some files exceeded 30 MB or used an unsupported format.' : '');
  }

  function markPoint(event) {
    const point = element => {
      const rect = element.getBoundingClientRect();
      return { x: position(100 * (event.clientX - rect.left) / rect.width, 50),
        y: position(100 * (event.clientY - rect.top) / rect.height, 50) };
    };
    const r = room();
    const canvas = event.target.closest('#studioCanvas');
    const plan = event.target.closest('#studioLocation .studio-plan-image');
    if (r && canvas && markerId) {
      const el = r.elements.find(item => item.id === markerId);
      if (el) el.marker = point(canvas);
      markerId = '';
      refresh();
    } else if (r && plan && markingPlan) {
      r.highlight = point(plan);
      markingPlan = false;
      refresh();
    }
  }

  function editorAction(event) {
    const control = event.target.closest('button[data-studio]');
    const r = room();
    if (!control || !r) return;
    const action = control.dataset.studio;
    const elementId = control.closest('[data-element]')?.dataset.element;
    const layerId = control.closest('[data-layer]')?.dataset.layer;
    const el = r.elements.find(item => item.id === elementId);
    const layerIndex = r.layers.findIndex(item => item.id === layerId);
    switch (action) {
      case 'send-models': sendToModels(); return;
      case 'find-element': sendToModels(el); return;
      case 'add-element': {
        const entry = makeElement('', '', nextElement(r));
        r.elements.push(entry);
        refresh();
        q('[data-element="' + entry.id + '"] input').focus();
        return;
      }
      case 'marker':
        markerId = el.id;
        status('Click the collage to place marker ' + el.number + '.');
        q('#studioCanvas').classList.add('placing');
        q('#studioCanvas').scrollIntoView({ block: 'center' });
        return;
      case 'highlight':
        markingPlan = true;
        q('#studioLocation').classList.add('placing');
        status('Click the floor plan to mark the room location.');
        return;
      case 'clear-marker': el.marker = null; break;
      case 'unlink-model': el.model = null; break;
      case 'remove-element': r.elements = r.elements.filter(item => item !== el); break;
      case 'remove-layer': r.layers.splice(layerIndex, 1); break;
      case 'layer-up':
      case 'layer-down': {
        const target = layerIndex + (action === 'layer-up' ? 1 : -1);
        if (!r.layers[target]) return;
        [r.layers[layerIndex], r.layers[target]] = [r.layers[target], r.layers[layerIndex]];
        break;
      }
      case 'remove-reference':
        r.references = r.references.filter(item => item.id !== control.closest('[data-reference]').dataset.reference);
        break;
      case 'print': exportProject('print'); return;
      case 'gallery': exportProject('gallery'); return;
      case 'backup': exportProject('backup'); return;
      default: return;
    }
    refresh();
  }

  const getAssets = p => p.rooms.flatMap(r => [...r.layers, ...r.references, r.location, r.detail].filter(asset => asset?.file));
  const asDataUrl = file => new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result);
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(file);
  });

  async function exportProject(kind) {
    const p = structuredClone(current());
    const popup = kind === 'print' ? window.open('', '_blank') : null;
    if (kind === 'print' && !popup) {
      status('Allow pop-ups for this website to open the A3 print view.');
      return;
    }
    try {
      const encoded = new Map();
      for (const asset of getAssets(p)) encoded.set(asset.id, await asDataUrl(asset.file));
      const getUrl = asset => asset ? encoded.get(asset.id) || '' : '';
      const filename = p.name.replace(/[^a-z0-9\u0080-\uffff]+/gi, '-').replace(/^-|-$/g, '') || 'moodboard';
      if (kind === 'backup') {
        for (const asset of getAssets(p)) {
          asset.data = encoded.get(asset.id);
          delete asset.file;
        }
        download(JSON.stringify({ version: 1, project: p }), 'application/json', filename + '-board.json');
      } else {
        const html = galleryHtml(p, getUrl, kind === 'print');
        if (kind === 'gallery') download(html, 'text/html;charset=utf-8', filename + '-gallery.html');
        else {
          popup.document.open();
          popup.document.write(html);
          popup.document.close();
        }
      }
    } catch {
      popup?.close();
      status('The export could not be completed. Try again with smaller images.');
    }
  }

  function galleryHtml(p, getUrl, print) {
    const sheets = p.rooms.map(r => {
      const number = sheetNumber(p, r);
      const key = r.elements.map(el => '<li><span class="studio-marker">' + esc(el.number) + '</span><div><b>' + esc(el.title) +
        '</b><p>' + esc(el.description) + '</p>' + modelLink(el.model) + '</div></li>').join('');
      return '<article id="room-' + number + '"><aside class="sheet-rail"><b>Narrative</b><span>' + esc(p.name) + '</span><strong>MB ' + number +
        '</strong><span>MOODBOARD</span></aside><div class="sheet-body"><h2>' + number + ' / ' + esc(r.title) +
        '</h2><p class="sheet-floor">' + esc(r.floor) + '</p><div class="sheet-grid"><div class="sheet-visual"><div class="studio-canvas">' +
        collage(r, getUrl) + '</div>' + (r.notes ? '<p>' + esc(r.notes) + '</p>' : '') + '</div><div class="sheet-spec">' +
        '<div class="sheet-references">' + r.references.slice(0, 2).map(ref => {
          const link = sourceUrl(ref.source);
          const content = imageMarkup(ref, getUrl) || esc(ref.name);
          return link ? '<a href="' + esc(link) + '">' + content + '</a>' : content;
        }).join('') + '</div><ol>' + key + '</ol>' +
        (r.location ? '<h3>Floor location plan</h3>' + planImage(r.location, getUrl, r.highlight) : '') +
        (r.detail ? '<h3>Zone close-up</h3>' + planImage(r.detail, getUrl) : '') +
        '</div></div></div></article>';
    }).join('');
    return '<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">' +
      '<title>' + esc(p.name) + ' / Moodboard</title><style>' + galleryStyles + '</style><main><header><h1>' + esc(p.name) +
      '</h1><nav aria-label="Room sheets">' + p.rooms.map(r => '<a href="#room-' + sheetNumber(p, r) + '">' +
        esc(r.floor + ' / ' + r.title) + '</a>').join('') + '</nav>' +
      (print ? '<button type="button" onclick="window.print()">Print / save as PDF</button>' : '') + '</header>' +
      sheets + '</main></html>';
  }

  const galleryStyles = [
    '*{box-sizing:border-box}body{margin:0;background:#f1eee7;color:#38322a;font:15px Arial,sans-serif}main>header{padding:24px;max-width:1400px;margin:auto}nav{display:flex;gap:12px;flex-wrap:wrap}a{color:#536048}header button{margin:16px 0;padding:8px 16px}',
    'article{display:grid;grid-template-columns:90px minmax(0,1fr);gap:20px;background:white;padding:24px;margin:12px auto 28px;max-width:1400px;overflow-wrap:anywhere}.sheet-rail{display:grid;gap:16px;align-content:start;border-right:1px solid #ddd8cc;padding-right:12px}.sheet-body h2{margin:0}.sheet-floor{margin:4px 0 18px;color:#716d63}.sheet-grid{display:grid;grid-template-columns:minmax(0,2.5fr) minmax(0,1fr);gap:20px}.sheet-spec img{max-width:100%;max-height:130px;object-fit:contain}.sheet-spec h3{margin:6px 0;font-size:1em}.sheet-spec ol{padding:0;list-style:none}.sheet-spec li{display:flex;gap:6px;margin-bottom:8px;break-inside:avoid}.sheet-spec p{margin:2px 0}.sheet-spec .studio-marker{position:static;transform:none;flex:none}.sheet-references{display:flex;gap:4px}.sheet-references>*{max-width:48%}',
    '.studio-canvas{width:100%;aspect-ratio:744/624;position:relative;overflow:hidden;background:#fbfaf7}.studio-layer,.studio-marker,.studio-plan-point{position:absolute}.studio-layer img{width:100%;display:block}.studio-marker{transform:translate(-50%,-50%);display:grid;place-items:center;min-width:1.6em;height:1.6em;border-radius:50%;background:#6a735c;color:white;border:1px solid white}.studio-plan-image{position:relative;display:inline-block}.studio-plan-image img{display:block}.studio-plan-point{transform:translate(-50%,-50%);width:1.15em;height:1.15em;background:#6a735c66;border:1px solid #6a735c;border-radius:50%}',
    '@media(max-width:700px){article{grid-template-columns:1fr;padding:14px}.sheet-rail{display:flex;border-right:0;flex-wrap:wrap}.sheet-grid{grid-template-columns:1fr}}',
    '@page{size:A3 landscape;margin:11mm}@media print{body{background:white;font-size:10pt;print-color-adjust:exact;-webkit-print-color-adjust:exact}main>header{display:none}article{margin:0;padding:0;break-before:page;grid-template-columns:22mm minmax(0,1fr);gap:6mm}article:first-of-type{break-before:auto}.sheet-grid{grid-template-columns:minmax(0,2.5fr) minmax(0,1fr);gap:6mm}.studio-canvas{max-height:239mm}.sheet-spec img{max-height:35mm}.sheet-spec li{margin-bottom:4px}}'
  ].join('\n');

  async function restoreBoard(file) {
    if (!file || !ready) return;
    try {
      const envelope = JSON.parse(await file.text());
      const p = envelope.project;
      const validId = value => typeof value === 'string' && /^[a-z0-9-]{1,100}$/i.test(value);
      const validRoom = r => r && validId(r.id) && typeof r.title === 'string' && typeof r.floor === 'string' &&
        ['layers', 'references', 'elements'].every(key => Array.isArray(r[key]) && r[key].every(item => item && validId(item.id))) &&
        r.elements.every(el => Number.isSafeInteger(el.number) && el.number > 0 && typeof el.title === 'string' && typeof el.description === 'string');
      if (envelope.version !== 1 || typeof p?.name !== 'string' || !Array.isArray(p.rooms) || !p.rooms.every(validRoom)) throw Error();
      const assets = p.rooms.flatMap(r => [...r.layers, ...r.references, r.location, r.detail].filter(asset => asset?.data));
      for (const asset of assets) {
        if (!/^data:image\/(?:png|jpeg|webp|avif);base64,[a-z0-9+/=]+$/i.test(asset.data)) throw Error();
        asset.file = await (await fetch(asset.data)).blob();
        delete asset.data;
      }
      p.id = id();
      delete p.catalogueId;
      if (p.workflow) { p.workflow.approval = null; p.workflow.outputs = {}; }
      p.roomId = p.rooms.some(r => r.id === p.roomId) ? p.roomId : p.rooms[0]?.id || '';
      workspace.boards.push(p);
      workspace.projectId = p.id;
      refresh('Restored a separate copy of ' + p.name + '.');
    } catch {
      status('This file is not a supported Narrative board backup.');
    }
  }

  q('#studioSkip').addEventListener('click', event => {
    const target = !q('#studioProduction').hidden ? q('#studioProduction') : !board.hidden ? board : null;
    if (!target) return;
    event.preventDefault();
    target.focus();
  });
  for (const link of areaLinks()) {
    link.addEventListener('click', () => requestAnimationFrame(() => {
      setArea(true);
      window.scrollTo(0, 0);
    }));
  }
  window.addEventListener('hashchange', () => setArea());
  board.addEventListener('submit', writeForm);
  editor.addEventListener('change', event => {
    if (event.target.type === 'file') addImages(event.target);
    else updateField(event);
  });
  editor.addEventListener('input', event => {
    if (event.target.dataset.field || event.target.dataset.roomField) updateField(event);
  });
  editor.addEventListener('click', editorAction);
  editor.addEventListener('click', markPoint);
  q('#studioAddModel').addEventListener('click', () => { if (active && ready) addCatalogueModel(active); });
  document.addEventListener('studio-pdf-import', event => importPdf(event.detail));
  handoffPanel.addEventListener('change', changeSearch);
  handoffPanel.addEventListener('click', event => {
    if (event.target.id !== 'studioLeaveSearch') return;
    handoff = null;
    renderHandoff();
    runModelSearch('');
    q('#search').focus();
  });
  for (const [open, close, form] of [
    ['#studioNewProject', '#studioCancelProject', '#studioCreateProject'],
    ['#studioNewRoom', '#studioCancelRoom', '#studioCreateRoom']
  ]) {
    q(open).addEventListener('click', () => {
      if (!ready) return;
      q(form).hidden = false;
      q(form + ' input').focus();
    });
    q(close).addEventListener('click', () => {
      q(form).reset();
      q(form).hidden = true;
      q(open).focus();
    });
  }
  switcher.addEventListener('change', () => {
    workspace.projectId = switcher.value;
    markerId = '';
    markingPlan = false;
    q('#studioCreateRoom').hidden = true;
    refresh();
  });
  roomList.addEventListener('click', event => {
    const control = event.target.closest('button[data-room]');
    if (!control) return;
    markerId = '';
    markingPlan = false;
    current().roomId = control.dataset.room;
    refresh();
    roomList.querySelector('[aria-current]').focus();
  });
  q('#studioRestore').addEventListener('change', event => {
    const file = event.target.files[0];
    event.target.value = '';
    restoreBoard(file);
  });
  window.NarrativeStudio = {
    current, projects: () => workspace.boards, save: saveBoard,
    select(value) { workspace.projectId = workspace.boards.some(p => p.id === value) ? value : ''; refresh(); },
    backup: () => exportProject('backup')
  };
  setArea();
  db.then(storage => {
    const request = storage.transaction('boards').objectStore('boards').get('workspace');
    request.onsuccess = () => {
      if (request.result?.version === 1) workspace = request.result;
      ready = true;
      renderBoard();
    };
    request.onerror = () => {
      ready = true;
      renderBoard();
      status('Saved boards could not be read. You can restore a board backup.');
    };
  }).catch(() => {
    ready = true;
    renderBoard();
    status('Browser storage is unavailable. Keep a board backup of your work.');
  });
})();
