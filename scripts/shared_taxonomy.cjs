const resources = {
  'Materials & Textures': 'material_texture', HDRI: 'hdri',
  'Plugins & Add-ons': 'plugin_script', 'Courses & Tutorials': 'course', '3D Software': 'app'
};
const softwareChannels = new Set(['1375941084', '1755696001', '1873350519']);
const resourceCategory = Object.fromEntries(Object.entries(resources).map(([category, type]) => [type, category]));

function classify(record) {
  const {t: title = '', cap: caption = '', c: category, g: group} = record;
  const tags = (record.tg || []).join(' ');
  const filenames = (record.f || []).map(file => file[0]).join(' ');
  const text = [title, caption, filenames].join(' ');
  const software = softwareChannels.has(String(record.ch)) || /\b(?:software installer|render engine|3ds max plugin|software installation)\b/i.test(tags);
  const type = resources[category] || (group === 'Scenes' ? 'scene' : group === 'Uncategorized' ? 'unknown' : 'model');
  const packageText=text.replaceAll('_',' ');
  if (/\b(?:keygen|activator|pre[- ]?activated|license bypass|repack)\b/i.test(packageText)) {
    return {exclude:'Source caption or package name identifies possible software activation bypass'};
  }
  if (/\bcrack(?:ed)?\b/i.test(packageText)) {
    // A physical crack is common on finish swatches, product names and distressed furniture.
    const physical=/\b(?:textures?|surfaces?|pbr|ice|leather|plaster|concrete|stone|rug|ceramic|wood|glass|asphalt|table|sofa|light|sconce|wall art|brick|tile|sand|mud|soil|rock|marble|furniture|decor)\b/i.test(title+' '+tags);
    const installer=software || ['app','plugin_script'].includes(type) ||
      /\b(?:installer|serial key|license key|full crack|crack for|patched executable)\b/i.test(text+' '+tags);
    if(installer || !physical)return {exclude:'Possible software crack or activation bypass'};
  }
  if (software && /\b(?:full crack|crack(?:ed)?|keygen|activator|repack|pre[- ]?activated|license bypass)\b/i.test(tags)) {
    return {exclude: 'Source tags identify cracked or activation-bypassed software'};
  }
  if (/^(?:sponsored post|channel advertisement|discount code|promo code|advertise with us)\b/i.test(title) &&
      !record.f?.length && /\b(?:sponsor|discount|promot|advertis|coupon)/i.test(caption)) {
    return {exclude: 'Promotional post without an indexed asset'};
  }
  function correction(target, reason, displayCategory = resourceCategory[target]) {
    return target === type && category === displayCategory ? {type, category} : {type: target, category: displayCategory, reason};
  }
  if (/\b(?:archviz|modeling|modelling|blender|unreal engine|3ds max|animation)\b/i.test(text) &&
      /\b(?:course|masterclass|tutorial)\b/i.test(title) && /\b(?:course|tutorial|training|classes|lessons|masterclass)\b/i.test([tags,caption,filenames].join(' '))) {
    return correction('course','Training title corroborated by source tags, caption or file names.');
  }
  if (software && /\b(?:plug-?ins?|maxscript|scripts?|addons?|add-ons?)\b/i.test(title) &&
      !/\b(?:logo|intro|scene|shape)\b/i.test(title) && /\b(?:plugin|plug-in|script|addon|add-on|software|renderer|extension|tool)\b/i.test(tags+' '+caption)) {
    return correction('plugin_script','Software source and technical metadata identify a plugin or script.');
  }
  if (software && /\b(?:software|installer)\b/i.test(title) && /\b(?:install(?:er|ation)?|software|application)\b/i.test(tags) && !/\b(?:model|plug-?in)\b/i.test(title)) {
    return correction('app','Software source and installer title identify a desktop application.');
  }
  if (/\bhdri(?:s)?\b/i.test(title) && /\b(?:hdri|environment map|ibl|panorama)\b/i.test([tags,caption,filenames].join(' '))) {
    return correction('hdri','The title and source metadata identify an HDR environment map.');
  }
  if (/\b(?:texture pack|pbr texture set)\b/i.test(title) && /\b(?:textures?|pbr|surface material)\b/i.test([tags,caption,filenames].join(' '))) {
    return correction('material_texture','Texture-pack title corroborated by the original source metadata.');
  }
  if (category === 'Courses & Tutorials' && record.claimedIds?.length && !software && !/\b(?:masterclass|tutorial|video course)\b/i.test(text)) {
    const subjects = [
      [/\b(?:tent|snowboard|playground|fitness equipment|gym equipment|treadmill|exercise machine|chess set|pirate ship attraction)\b/i, 'Play & sports'],
      [/\b(?:barbecue grill)\b/i, 'Appliances & Electronics'],
      [/\b(?:sculptures?|kitchen shelf accessories)\b/i, 'Decor & Accessories'],
      [/\b(?:curtains?)\b/i, 'Rugs & Curtains'],
      [/\b(?:cabinet handles)\b/i, 'Wardrobes & Storage']
    ];
    for (const [pattern, subject] of subjects) {
      if (pattern.test(title) && pattern.test(tags+' '+caption)) return correction('model','Product title and source context describe a physical object with a claimed model ID.',subject);
    }
    if (/#(?:sport|sports|sport_equipments?)\b/i.test(caption) && /(?:training_apparatus|treadmill|cross_trainer|exercise machine|fitness)/i.test(tags)) {
      return correction('model','Sports-equipment tags, source caption and archive model ID identify an exercise asset.','Play & sports');
    }
  }
  if (category === 'Materials & Textures' && /\bstorage baskets? with\b/i.test(title) && /#basket\b/i.test(caption)) {
    return correction('model','The source caption and title identify a storage basket with a described finish.','Decor & Accessories');
  }
  return {type, category};
}
module.exports = {classify};
