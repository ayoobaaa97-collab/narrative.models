(() => {
  'use strict';
  const root = document.querySelector('#studioProduction');
  const core = window.NarrativeWorkflow;
  const studio = () => window.NarrativeStudio;
  const names = { sketchup: 'SketchUp', max: '3ds Max', revit: 'Revit' };
  const stage = () => location.hash.slice(1);
  const escape = value => esc(value ?? '');
  const field = (key, label, value, multiline = false) => '<label>' + label + (multiline ?
    '<textarea rows="3" data-workflow="' + key + '">' + escape(value) + '</textarea>' :
    '<input maxlength="250" data-workflow="' + key + '" value="' + escape(value) + '">') + '</label>';
  const choose = (action, label, accept) => '<label class="studio-file">' + label +
    '<input type="file" data-production-file="' + action + '" accept="' + accept + '"></label>';
  const option = (value, label, current) => '<option value="' + escape(value) + '"' + (value === current ? ' selected' : '') + '>' + escape(label) + '</option>';
  const fileLabel = f => f ? escape(f.name) + ' · ' + (f.size / 1048576).toFixed(1) + ' MB' : 'No file registered';
  function message(text) { document.querySelector('#productionStatus').textContent = text; }
  function updateReadiness() {
    const p = studio().current();
    if (!p) return;
    const issues = core.blockers(p, stage());
    const section = root.querySelector('.production-side section');
    if (section) section.innerHTML = '<h2>Automatic handoff</h2><p>Room IDs, selected models and the latest brief stay together. Readiness updates as you edit.</p><p class="production-state">' +
      (issues.length ? issues.length + ' inputs to resolve' : 'Ready for desktop handoff') + '</p>' +
      (issues.length ? '<ul>' + issues.map(text => '<li>' + escape(text) + '</li>').join('') + '</ul>' : '<p>Download the handoff to continue with the desktop assistant.</p>');
    const output = root.querySelector('.production-output');
    if (output) {
      const saved = core.currentOutput(p, stage());
      output.textContent = saved ? saved.file.name : core.state(p).outputs[stage()] ? 'Previous result is out of date. Register the updated native file.' : 'No file registered';
    }
    for (const step of ['sketchup','max','revit']) {
      const span = root.querySelector('.production-steps a[href="#' + step + '"] span');
      if (span) span.textContent = step === 'revit' && !core.approved(p) ? 'Awaiting approval' : core.blockers(p, step).length ? 'Needs inputs' : 'Handoff ready';
    }
  }
  function render() {
    if (!names[stage()] || !studio()) return;
    const p = studio().current();
    const s = stage();
    root.innerHTML = '<div class="studio-intro"><div><p class="production-eyebrow">ONE PROJECT / FIVE STAGES</p><h1>' + names[s] +
      '<span>.</span></h1><p>' + ({ sketchup: 'Bring the source model into your design workflow.', max: 'Carry the design into materials, lighting and renders.', revit: 'Turn the approved design into coordinated working drawings.' })[s] +
      '</p></div><span class="production-connection">Desktop execution not connected</span></div>' +
      '<div class="studio-project-tools"><label>Project <select id="productionProject">' + option('', 'Choose a project', p?.id) +
      studio().projects().map(item => option(item.id, item.name, p?.id)).join('') + '</select></label><a class="outline-button" href="#moodboard">Edit moodboard</a>' +
      (p ? '<button class="outline-button" data-production="backup">Project backup</button><button class="dark-button" data-production="export">Download workflow handoff</button>' : '') + '</div>' +
      '<p id="productionStatus" role="status" aria-live="polite"></p>';
    if (!p) {
      root.insertAdjacentHTML('beforeend', '<div class="studio-empty"><h2>Start with one shared project</h2><p>Create a project in Moodboard. Its rooms and model selections will appear in all three production tabs.</p><a class="dark-button" href="#moodboard">Create a moodboard project</a></div>');
      return;
    }
    const w = core.state(p), blockers = core.blockers(p, s), items = core.modelItems(p);
    const out = core.currentOutput(p, s), approval = core.approved(p);
    const steps = ['moodboard', 'models', 'sketchup', 'max', 'revit'];
    root.insertAdjacentHTML('beforeend', '<nav class="production-steps" aria-label="Project workflow">' + steps.map((step, i) => {
      const label = names[step] || (step === 'models' ? 'Models' : 'Moodboard');
      const detail = step === 'moodboard' ? p.rooms.length + ' rooms' : step === 'models' ? items.length + ' selections' :
        step === 'revit' && !approval ? 'Awaiting approval' : core.blockers(p, step).length ? 'Needs inputs' : 'Handoff ready';
      return '<a href="#' + step + '"' + (s === step ? ' aria-current="step"' : '') + '><small>0' + (i + 1) + '</small><b>' + label + '</b><span>' + detail + '</span></a>';
    }).join('') + '</nav><div class="production-grid"><div class="production-main" id="productionFields"></div><aside class="production-side"><section><h2>Automatic handoff</h2><p>Room IDs, selected models and the latest brief stay together. Readiness updates when you save inputs.</p><p class="production-state">' + (blockers.length ? blockers.length + ' inputs to resolve' : 'Ready for desktop handoff') + '</p>' +
      (blockers.length ? '<ul>' + blockers.map(text => '<li>' + escape(text) + '</li>').join('') + '</ul>' : '<p>Download the handoff to continue with the desktop assistant.</p>') +
      '</section><section><h2>Execution</h2><p>This website prepares and tracks the project. Native conversion, modeling, rendering and drawing generation require a desktop assistant connection.</p><p>No native application has been started.</p></section>' +
      '<section><h2>Project files</h2><p>File registration saves names and sizes in this browser. Original files remain on your computer. Handoffs and backups contain file references, not CAD files.</p></section></aside></div>');
    const fields = document.querySelector('#productionFields');
    const card = (heading, content) => '<section><h2>' + heading + '</h2>' + content + '</section>';
    if (s === 'sketchup') {
      fields.innerHTML = card('Source model', '<p>Choose the .skp file you will supply to the desktop assistant. Confirm its units before conversion.</p><div class="production-file-row">' +
        choose('source', 'Register SketchUp file', '.skp') + '<span>' + fileLabel(w.source) + '</span></div>' +
        field('sourcePath', 'Original file location (optional)', w.sourcePath) + '<div class="production-pair">' + field('revision', 'Design revision', w.revision) +
        '<label>Source units<select data-workflow="units">' + [['', 'Choose units'], ['mm', 'Millimetres'], ['cm', 'Centimetres'], ['m', 'Metres'], ['in', 'Inches'], ['ft', 'Feet']].map(([v,l]) => option(v,l,w.units)).join('') + '</select></label></div>') +
        card('Rooms carried forward', '<p>Keep plan labels and floor names consistent with the model.</p><ul class="production-rooms">' + p.rooms.map(r => '<li><b>' + escape(r.title) + '</b><span>' + escape(r.floor) + ' · ' + r.elements.length + ' elements</span></li>').join('') + '</ul><a class="outline-button" href="#max">Continue to 3ds Max</a>');
    } else if (s === 'max') {
      fields.innerHTML = card('Visualization brief', '<label>Renderer<select data-workflow="renderer">' + ['Corona','V-Ray','Arnold','Other'].map(v => option(v,v,w.renderer)).join('') + '</select></label>' +
        field('materials', 'Materials and finishes', w.materials, true) + field('lighting', 'Lighting direction', w.lighting, true) + field('cameras', 'Cameras and render deliverables', w.cameras, true)) +
        card('Selected model files', '<p>Verify each downloaded model and its usage rights before desktop import.</p>' + (items.length ? items.map(item => {
          const asset = w.assets[item.elementId] || {};
          return '<div class="production-asset" data-asset="' + escape(item.elementId) + '"><h3>' + escape(item.room + ' / ' + item.title) + '</h3><p>' + escape(item.model.name) + '</p>' +
            '<label>Local model path<input data-asset-field="path" value="' + escape(asset.path) + '"></label><label class="production-check"><input type="checkbox" data-asset-field="rightsConfirmed"' + (asset.rightsConfirmed ? ' checked' : '') + '> I checked this source’s usage rights</label></div>';
        }).join('') : '<p>No catalogue models selected. You can continue with custom modeling or <a href="#models">browse Models</a>.</p>')) +
        card('Native scene result', '<p>After the desktop work, register the saved .max scene for this design revision. Required inputs are checked before registration.</p>' + choose('max', 'Register finished scene', '.max') +
          '<p class="production-output">' + fileLabel(out?.file) + '</p>' + (w.outputs.max && !out ? '<p class="production-stale">The previous result belongs to an earlier design. Register the updated scene.</p>' : '') +
          '<a class="outline-button" href="#revit">Review approval and drawings</a>');
    } else {
      fields.innerHTML = card('Design approval', '<p>Working drawings use an approved design revision and its registered 3ds Max result. Design changes require a new approval.</p>' +
        (approval ? '<p class="production-approved">Revision ' + escape(w.approval.revision) + ' approved by ' + escape(w.approval.reviewer) + ' · ' + escape(new Date(w.approval.at).toLocaleDateString()) + '</p><button class="outline-button" data-production="revoke">Revoke approval</button>' :
          (w.approval ? '<p class="production-stale">Previous approval is out of date.</p>' : '') +
          (core.currentOutput(p,'max') && !core.blockers(p,'max').length ? '<form id="productionApproval"><label>Approver name<input name="reviewer" required maxlength="120"></label><label class="production-check"><input name="confirmed" type="checkbox" required> I confirm design revision ' + escape(w.revision) + ' has been approved for working drawings.</label><button class="dark-button">Record design approval</button></form>' : '<p>Complete the visualization brief and register the current .max scene in 3ds Max first.</p>'))) +
        card('Working-drawing brief', field('drawings', 'Sheets, schedules and drawing requirements', w.drawings, true) + '<p>Use the office drawing standard. Confirm dimensions, levels and BIM elements during desktop production.</p>') +
        card('Revit result', (blockers.length ? '<p>Drawing production is gated until the inputs and design approval are complete.</p>' : choose('revit', 'Register Revit project', '.rvt')) + '<p class="production-output">' + fileLabel(out?.file) + '</p>' +
          (w.outputs.revit && !out ? '<p class="production-stale">The registered Revit file belongs to an earlier design.</p>' : ''));
    }
  }
  async function persist(text) { await studio().save(); render(); if (text) message(text); }
  root.addEventListener('input', event => {
    const input = event.target, p = studio().current();
    if (!p) return;
    const w = core.state(p);
    if (['sourcePath','revision','materials','lighting','cameras','drawings'].includes(input.dataset.workflow)) w[input.dataset.workflow] = input.value.trim();
    else if (input.dataset.assetField === 'path') {
      const id = input.closest('[data-asset]').dataset.asset;
      w.assets[id] ??= {};
      w.assets[id].path = input.value.trim();
    } else return;
    studio().save();
    updateReadiness();
  });
  root.addEventListener('change', async event => {
    const input = event.target;
    if (input.id === 'productionProject') { studio().select(input.value); render(); return; }
    const p = studio().current();
    if (!p) return;
    const w = core.state(p);
    try {
      if (input.dataset.workflow) {
        if (!['sourcePath','revision','units','renderer','materials','lighting','cameras','drawings'].includes(input.dataset.workflow)) return;
        w[input.dataset.workflow] = input.value.trim();
      } else if (input.dataset.assetField) {
        const id = input.closest('[data-asset]').dataset.asset;
        w.assets[id] ??= {};
        w.assets[id][input.dataset.assetField] = input.type === 'checkbox' ? input.checked : input.value.trim();
      } else if (input.dataset.productionFile) {
        const file = input.files[0];
        if (!file) return;
        if (input.dataset.productionFile === 'source') {
          if (!/\.skp$/i.test(file.name)) throw Error('Choose a SketchUp .skp file.');
          w.source = core.fileInfo(file);
        } else core.registerOutput(p, input.dataset.productionFile, file);
      } else return;
      if (input.tagName === 'TEXTAREA' || input.tagName === 'INPUT' && input.type === 'text') {
        await studio().save(); updateReadiness(); message('Saved. Workflow readiness updated.');
      } else await persist('Saved. Workflow readiness updated.');
    } catch (error) { message(error.message); }
  });
  root.addEventListener('click', async event => {
    const action = event.target.closest('[data-production]')?.dataset.production;
    const p = studio().current();
    if (!p || !action) return;
    if (action === 'export') {
      const filename = p.name.replace(/[^a-z0-9]+/gi, '-') || 'project';
      download(JSON.stringify(core.manifest(p), null, 2), 'application/json', filename + '-workflow.json');
      message('Workflow handoff downloaded. Original CAD files must be supplied separately.');
    } else if (action === 'backup') studio().backup();
    else if (action === 'revoke') { core.state(p).approval = null; await persist('Design approval revoked.'); }
  });
  root.addEventListener('submit', async event => {
    if (event.target.id !== 'productionApproval') return;
    event.preventDefault();
    const values = new FormData(event.target);
    try {
      if (!values.get('confirmed')) throw Error('Confirm the design approval.');
      core.approve(studio().current(), String(values.get('reviewer') || ''));
      await persist('Approval recorded for the current design revision.');
    } catch (error) { message(error.message); }
  });
  window.NarrativeProduction = { render };
  render();
})();
