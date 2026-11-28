'use strict';
// Suggests a classification for a newly discovered public post. Suggestions are never published without review.
// Order matters: exclusions first, then specific asset types that a room photo or a caption word could mislead.

const has = (re, s) => re.test(s);
const MATERIAL_CRACK = /(cracked|crackle|cracks?|craquel\w*|трещин\w*)\s*(marble|stone|concrete|plaster|wall|paint|earth|ground|glaze|ceramic|leather|wood|asphalt|texture|effect)|(marble|stone|concrete|plaster|wall|paint|earth|ground|glaze|ceramic|leather|wood|asphalt)\s*(with\s*)?(cracked|cracks?|crackle|трещин\w*)/i;
const SOFTWARE_CRACK = /\b(crack(ed)?|keygen|patch(ed|er)?|activator|activation|serial key|license key|кряк|взлом\w*|кейген|repack)\b/i;
const SOFTWARE_CONTEXT = /\b(3ds ?max|autocad|revit|v-?ray|corona|photoshop|lumion|d5|enscape|sketchup|windows|x64|setup|installer|\.exe|\.msi|plugin|software|version|v\d+(\.\d+)+)\b/i;

function classifyCandidate({ caption = '', filenames = [], channelSection = '' } = {}) {
  const files = filenames.join(' ');
  const text = (caption + ' ' + files).normalize('NFKC');
  const lower = text.toLowerCase();
  const reasons = [];

  // 1. Promotions with no asset attached.
  if (!filenames.length && has(/\b(subscribe|giveaway|discount|promo(tion)?|sale|order now|buy now|join (our|the) (channel|group)|vip access|скидк\w*|реклам\w*|подпис\w*|розыгрыш)\b/i, lower))
    return { decision: 'exclude', type: 'promotion', reasons: ['Promotional post without an attached asset'] };

  // 2. Software cracks — but physical cracks in materials/products are legitimate assets.
  if (has(SOFTWARE_CRACK, lower) && !has(MATERIAL_CRACK, lower) && has(SOFTWARE_CONTEXT, lower))
    return { decision: 'exclude', type: 'software_crack', reasons: ['Cracked/patched software is never catalogued'] };
  if (has(MATERIAL_CRACK, lower)) reasons.push('“crack” describes a physical surface, not software');

  // 3. HDRI before room/scene: an HDRI may show a room interior.
  if (has(/\bhdri?s?\b|\.hdr\b|\.exr\b|environment map|sky ?dome|spherical (panorama|map)|equirect/i, lower))
    return { decision: 'review', type: 'hdri', reasons: [...reasons, 'HDR/EXR or environment-map evidence (a room in the preview does not make it a scene)'] };

  // 4. Revit-only families need .rfa/.rvt evidence, not a caption mention of Revit.
  if (has(/\.rfa\b|\.rvt\b|\.rte\b/i, files) || has(/\brevit famil(y|ies)\b/i, lower) && has(/\.rfa\b/i, lower))
    return { decision: 'review', type: 'revit', reasons: [...reasons, 'Revit family file evidence'] };

  // 5. Plugins/scripts and apps: installer evidence outranks a rendered hero image.
  if (has(/\.(ms|mzp|mse|dlo|dlr|dlm|gup|bms|py|jsx|zxp|rbz|rbs)\b|\bplugin\b|\bscript\b|\badd-?on\b|forest ?pack|rail ?clone|tyflow|phoenix fd|\bплагин\w*|\bскрипт\w*/i, lower))
    return { decision: 'review', type: 'plugin_script', reasons: [...reasons, 'Plugin/script file or explicit plugin wording; source-stated compatibility only, not run'] };
  if (has(/\.(exe|msi|msix|dmg|apk)\b|\binstaller\b|\bsetup\b|\bportable\b|\bx64\b|\bfor windows\b|\bsoftware\b|\bпрограмм\w*/i, lower))
    return { decision: 'review', type: 'app', reasons: [...reasons, 'Installer evidence; the rendered hero image is marketing, not a model'] };

  // 6. Courses — but sports "training" apparatus is a product.
  const sportsApparatus = /\b(training|gym|fitness|workout)\s*(bench|machine|equipment|apparatus|station|rack|bike|treadmill|set)\b|\bтренаж\w*|\bsports? (equipment|apparatus)\b/i;
  if (has(sportsApparatus, lower)) reasons.push('“training” refers to sports equipment, not a course');
  else if (has(/\b(course|tutorial|lessons?|masterclass|training course|video course|webinar|курс\w*|урок\w*|обучени\w*)\b/i, lower) || (has(/\btraining\b/i, lower) && !has(/\.(max|fbx|obj|3ds|skp|blend)\b/i, files)))
    return { decision: 'review', type: 'course', reasons: [...reasons, 'Course/tutorial wording without model files'] };

  // 7. Materials: texture-set evidence, not just a material name in a furniture caption.
  const modelFiles = has(/\.(max|fbx|obj|3ds|skp|blend|c4d|gltf|glb|usdz?)\b/i, files);
  if (!modelFiles && has(/\b(seamless|tileable|pbr|texture( set)?|material|sbsar|displacement|normal map|roughness)\b|\bтекстур\w*|\bматериал\w*/i, lower))
    return { decision: 'review', type: 'material_texture', reasons: [...reasons, 'Texture/material wording without model files'] };

  // 8. Full scenes need explicit scene wording.
  if (has(/\b(full|complete|whole)\s+(scene|interior)\b|\bscene\b|\bсцен\w*|\bинтерьер\b/i, lower) && !has(sportsApparatus, lower))
    return { decision: 'review', type: 'scene', reasons: [...reasons, 'Explicit scene wording'] };

  return { decision: 'review', type: channelSection || 'model', reasons: [...reasons, 'Default: individual model pending visual review'] };
}

module.exports = { classifyCandidate };

if (require.main === module) {
  const assert = require('node:assert/strict');
  const cases = [
    ['HDRI showing a room', { caption: 'Interior HDRI 16k — living room with window light, 32-bit EXR', filenames: ['living_room_16k.exr'] }, 'hdri'],
    ['Installer with rendered hero image', { caption: 'Chaos Corona 12 for 3ds Max 2018-2025 — beautiful render inside', filenames: ['Corona12_setup.exe'] }, 'app'],
    ['Plugin archive', { caption: 'Forest Pack Pro 9 for 3ds Max', filenames: ['ForestPack9.rar'] }, 'plugin_script'],
    ['Sports “training” apparatus', { caption: 'Training bench and dumbbells set — gym equipment', filenames: ['training_bench.max'] }, 'model'],
    ['Video course', { caption: 'V-Ray interior lighting course, 24 lessons', filenames: ['lesson01.mp4'] }, 'course'],
    ['Cracked marble', { caption: 'Cracked marble slab 4K seamless PBR texture', filenames: ['cracked_marble_4k.zip'] }, 'material_texture'],
    ['Software crack', { caption: '3ds Max 2026 + crack keygen x64', filenames: ['3dsmax2026_crack.rar'] }, 'software_crack'],
    ['Promotion', { caption: 'Subscribe to our VIP channel — 50% discount today!', filenames: [] }, 'promotion'],
    ['Revit family', { caption: 'Pendant light', filenames: ['Подвес TAISHA 792790.rfa'] }, 'revit'],
    ['Caption mentions Revit only', { caption: 'Sofa model, also usable in Revit', filenames: ['sofa.max'] }, 'model'],
  ];
  for (const [label, input, expected] of cases) {
    const r = classifyCandidate(input);
    assert.equal(r.type, expected, label + ' → ' + r.type);
    console.log('ok  ' + label.padEnd(36) + r.type.padEnd(18) + r.reasons.join('; '));
  }
}
