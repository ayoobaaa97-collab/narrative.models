(function (root, factory) {
  const api = factory();
  if (typeof module === 'object' && module.exports) module.exports = api;
  else root.NarrativeWorkflow = api;
})(typeof window !== 'undefined' ? window : globalThis, function () {
  'use strict';
  const defaults = () => ({ version: 1, revision: '', units: '', source: null, sourcePath: '',
    renderer: 'Corona', materials: '', lighting: '', cameras: '', drawings: '', assets: {}, outputs: {}, approval: null });
  function state(p) {
    if (!p.workflow || p.workflow.version !== 1) p.workflow = defaults();
    for (const [key, value] of Object.entries(defaults())) {
      if (typeof value === 'string' && typeof p.workflow[key] !== 'string') p.workflow[key] = value;
    }
    for (const key of ['assets', 'outputs']) {
      if (!p.workflow[key] || typeof p.workflow[key] !== 'object' || Array.isArray(p.workflow[key])) p.workflow[key] = {};
    }
    return p.workflow;
  }
  const fileInfo = file => ({ name: file.name, size: file.size, lastModified: file.lastModified || 0 });
  const modelItems = p => p.rooms.flatMap(r => r.elements.filter(e => e.model).map(e => ({
    roomId: r.id, room: r.title, floor: r.floor, elementId: e.id, number: e.number,
    title: e.title, model: e.model
  })));
  function design(p) {
    const w = state(p);
    const visual = a => a ? { id: a.id, name: a.name, source: a.source, x: a.x, y: a.y, width: a.width,
      file: a.file ? fileInfo(a.file) : null } : null;
    return { projectId: p.id, name: p.name, revision: w.revision, source: w.source, sourcePath: w.sourcePath,
      units: w.units, renderer: w.renderer, materials: w.materials, lighting: w.lighting, cameras: w.cameras,
      assets: w.assets, rooms: p.rooms.map(r => ({ id: r.id, title: r.title, floor: r.floor, brief: r.brief,
        notes: r.notes, elements: r.elements, layers: r.layers.map(visual), references: r.references.map(visual),
        location: visual(r.location), detail: visual(r.detail), highlight: r.highlight })) };
  }
  const signature = p => JSON.stringify(design(p));
  const currentOutput = (p, stage) => {
    const out = state(p).outputs[stage];
    return out && out.design === signature(p) && (stage !== 'revit' || out.drawings === state(p).drawings && approved(p)) ? out : null;
  };
  function approved(p) {
    const a = state(p).approval;
    const out = currentOutput(p, 'max');
    return !!(a && out && a.design === signature(p) && a.output === JSON.stringify(out.file));
  }
  function blockers(p, stage) {
    const w = state(p), issues = [];
    if (!p.rooms.length) issues.push('Add the project rooms in Moodboard.');
    if (!w.revision.trim()) issues.push('Enter a design revision.');
    if (!w.source || !/\.skp$/i.test(w.source.name)) issues.push('Register the source SketchUp (.skp) file.');
    if (!['mm', 'cm', 'm', 'in', 'ft'].includes(w.units)) issues.push('Confirm the source model units.');
    if (stage === 'sketchup') return issues;
    if (!w.materials.trim()) issues.push('Add the materials brief.');
    if (!w.lighting.trim()) issues.push('Add the lighting brief.');
    if (!w.cameras.trim()) issues.push('Add the camera and render brief.');
    for (const item of modelItems(p)) {
      const asset = w.assets[item.elementId];
      if (!asset?.path?.trim() || !asset.rightsConfirmed) issues.push(item.room + ' / ' + item.title + ': confirm the local model file and usage rights.');
    }
    if (stage === 'revit') {
      if (!approved(p)) issues.push('Record design approval for the current 3ds Max result.');
      if (!w.drawings.trim()) issues.push('Add the working-drawing scope.');
    }
    return issues;
  }
  function registerOutput(p, stage, file, now = new Date().toISOString()) {
    if (!['max', 'revit'].includes(stage)) throw Error('Unknown production stage.');
    if (blockers(p, stage).length) throw Error('Complete this stage’s inputs first.');
    if (!(stage === 'max' ? /\.max$/i : /\.rvt$/i).test(file.name)) throw Error('Choose the native project file.');
    state(p).outputs[stage] = { file: fileInfo(file), design: signature(p), drawings: state(p).drawings, registeredAt: now,
      verification: 'user-registered; native contents not inspected by website' };
  }
  function approve(p, reviewer, now = new Date().toISOString()) {
    if (blockers(p, 'max').length || !currentOutput(p, 'max')) throw Error('Register the current 3ds Max result before approval.');
    if (!reviewer.trim()) throw Error('Enter the approver’s name.');
    state(p).approval = { reviewer: reviewer.trim(), at: now, revision: state(p).revision,
      design: signature(p), output: JSON.stringify(currentOutput(p, 'max').file) };
  }
  function manifest(p) {
    const w = state(p);
    return { schema: 'narrative-studio-workflow', version: 1, generatedAt: new Date().toISOString(),
      project: design(p), drawings: w.drawings, approval: approved(p) ? w.approval : null,
      sourceFilesIncluded: false, nativeExecution: 'Desktop integration required; no native work has been started by this website.',
      jobs: ['sketchup', 'max', 'revit'].map(stage => ({ stage, blockers: blockers(p, stage),
        status: blockers(p, stage).length ? 'blocked' : 'awaiting-desktop-execution',
        registeredOutput: currentOutput(p, stage),
        steps: stage === 'sketchup' ? ['Verify source file, units, levels and room mapping', 'Prepare compatible exchange geometry without changing the source'] :
          stage === 'max' ? ['Inspect import capability and geometry scale', 'Resolve licensed assets and room assignments', 'Apply materials, lighting and cameras from the brief', 'Render, review and save a separate native scene'] :
            ['Verify design approval and measured dimensions', 'Build native BIM elements with the office template', 'Prepare coordinated views, schedules and sheets', 'Review and export working drawings'] })) };
  }
  return { state, fileInfo, modelItems, signature, blockers, currentOutput, approved, registerOutput, approve, manifest };
});
