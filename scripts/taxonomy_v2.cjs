'use strict';
/*
  narrative.models category tree v2 (two levels: group › subcategory), modelled on common archviz catalogues.
  Every record keeps its asset type (section) and its original source category; the tree adds a finer,
  rule-based placement with recorded evidence. Rule placements are NOT visual reviews.

  Term syntax: plain English words also match a plural s/es; a trailing * is a stem (prefix) match, used for Russian
  and Arabic inflections; terms may contain spaces.
*/
const VERSION = 'tree-v2-2026-11-28';

const B = '(?<![\\p{L}\\p{N}])', E = '(?![\\p{L}\\p{N}])';
function rx(terms) {
  const parts = terms.map(t => {
    const stem = t.endsWith('*');
    // '*' anywhere is a stem wildcard (letters/digits); everything else is literal.
    const w = t.split('*').map(p => p.replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/ /g, '[\\s_-]*')).join('[\\p{L}\\p{N}]*');
    const arabic = /[\u0600-\u06ff]/.test(w) ? '(?:ال)?' : '';
    if (stem) return arabic + w;
    if (t.includes('*')) return arabic + w + E;
    return arabic + w + (/^[a-z]/.test(w) ? '(?:e?s)?' : '') + E;
  });
  return new RegExp(B + '(?:' + parts.join('|') + ')', 'iu');
}
const R = (group, sub, terms) => ({ group, sub, re: rx(terms), terms });

// ---------- Models: specific before generic; earlier rules win ----------
const MODEL_RULES = [
  // Kids room before furniture so "kids bed" is not an adult bed
  R('Kids room', 'Toys', ['toy', 'plush', 'teddy', 'tricycle', 'rocking horse', 'игрушк*', 'плюшев*', 'العاب*']),
  R('Kids room', 'Kids beds', ['crib', 'cot', 'bunk bed', 'kids bed', 'children bed', 'baby bed', 'детск* кроват*', 'кроватк*', 'двухъярусн*']),
  R('Kids room', 'Kids furniture', ['kids', 'kid', 'children', 'childrens', 'child', 'baby', 'nursery', 'детск*', 'детей', 'اطفال']),
  // Sports equipment before furniture: a training bench is not a seat
  R('Other models', 'Sports & fitness', ['training bench', 'weight bench', 'gym', 'fitness', 'treadmill', 'dumbbell', 'barbell', 'exercise bike', 'тренажер*', 'тренажёр*', 'гантел*']),
  // Furniture
  R('Furniture', 'Bar stools', ['bar stool', 'barstool', 'bar chair', 'counter stool', 'барн* стул*', 'барн* табурет*']),
  R('Furniture', 'Office furniture', ['office chair', 'desk chair', 'gaming chair', 'workstation', 'office desk', 'reception desk', 'conference table', 'meeting table', 'office furniture', 'офисн*', 'ресепшн*']),
  R('Furniture', 'Dressing tables', ['dressing table', 'vanity table', 'makeup table', 'туалетн* стол*', 'трюмо']),
  R('Furniture', 'TV walls & media units', ['tv wall', 'tv unit', 'tv stand', 'tv cabinet', 'media unit', 'media console', 'тв зон*', 'тумб* под тв', 'тв стен*']),
  R('Furniture', 'Consoles', ['console table', 'console', 'консол*']),
  R('Furniture', 'Headboards', ['headboard', 'изголов*']),
  R('Furniture', 'Hallway furniture', ['hallway', 'entryway', 'shoe cabinet', 'shoe rack', 'coat rack', 'coat stand', 'coat hanger', 'прихож*', 'обувниц*', 'вешалк*']),
  R('Furniture', 'Tables & chairs sets', ['table and chair', 'table with chair', 'tables and chair', 'dining set', 'dining group', 'table & chair', 'стол и стул*', 'стол со стул*', 'обеденн* групп*']),
  R('Furniture', 'Sideboards & chests of drawers', ['sideboard', 'chest of drawers', 'dresser', 'commode', 'credenza', 'buffet', 'nightstand', 'night stand', 'bedside table', 'bedside', 'комод*', 'тумб*', 'буфет*', 'прикроватн*']),
  R('Furniture', 'Desks', ['desk', 'writing table', 'study table', 'письменн* стол*']),
  R('Furniture', 'Coffee & side tables', ['coffee table', 'side table', 'end table', 'cocktail table', 'журнальн* стол*', 'кофейн* стол*', 'приставн* стол*']),
  R('Furniture', 'Dining tables', ['dining table', 'обеденн* стол*']),
  R('Furniture', 'Other soft seating', ['pouf', 'pouffe', 'ottoman', 'bench', 'banquette', 'daybed', 'chaise', 'chaise longue', 'beanbag', 'bean bag', 'window seat', 'пуф*', 'банкетк*', 'скамь*', 'кушетк*', 'оттоман*', 'софа']),
  R('Furniture', 'Sofas', ['sofa', 'couch', 'sectional', 'chesterfield', 'loveseat', 'settee', 'диван*', 'كنب*', 'صوفا']),
  R('Furniture', 'Armchairs', ['armchair', 'arm chair', 'lounge chair', 'recliner', 'accent chair', 'wing chair', 'wingback', 'кресл*']),
  R('Furniture', 'Tables', ['table', 'стол', 'столы', 'столик*', 'طاول*']),
  R('Furniture', 'Chairs', ['chair', 'stool', 'стул*', 'табурет*', 'كرسي', 'كراسي']),
  R('Furniture', 'Beds', ['bed', 'кроват*', 'سرير', 'اسرة']),
  R('Furniture', 'Wardrobes & cabinets', ['wardrobe', 'closet', 'cabinet', 'cupboard', 'display case', 'showcase', 'vitrine', 'armoire', 'шкаф*', 'гардероб*', 'витрин*', 'خزان*']),
  R('Furniture', 'Racks & shelves', ['shelf', 'shelves', 'shelving', 'rack', 'bookcase', 'bookshelf', 'стеллаж*', 'полк*', 'этажерк*']),
  // Lighting
  R('Lighting', 'Street lighting', ['street light', 'street lamp', 'lamp post', 'lamppost', 'bollard', 'garden light', 'outdoor light', 'уличн* светил*', 'уличн* фонар*', 'фонар*']),
  R('Lighting', 'Neon', ['neon', 'неон*']),
  R('Lighting', 'Technical lighting', ['track light', 'track system', 'linear light', 'led strip', 'magnetic track', 'downlight', 'трек*', 'линейн* светил*', 'профил*', 'магнитн*']),
  R('Lighting', 'Table lamps', ['table lamp', 'desk lamp', 'bedside lamp', 'настольн* ламп*']),
  R('Lighting', 'Floor lamps', ['floor lamp', 'standing lamp', 'торшер*']),
  R('Lighting', 'Wall lights', ['wall light', 'wall lamp', 'sconce', 'бра', 'настенн* светил*']),
  R('Lighting', 'Pendant lights', ['pendant', 'chandelier', 'hanging lamp', 'hanging light', 'suspension', 'люстр*', 'подвес*', 'ثريا']),
  R('Lighting', 'Ceiling lights', ['ceiling light', 'ceiling lamp', 'flush mount', 'потолочн*', 'плафон*']),
  R('Lighting', 'Spotlights', ['spot', 'spotlight', 'spot light', 'спот*', 'точечн*']),
  R('Lighting', 'Other lighting', ['lamp', 'light', 'lighting', 'lantern', 'светил*', 'ламп*', 'освещ*', 'اضاءة', 'مصباح']),
  // Bathroom
  R('Bathroom', 'Towel rails', ['towel rail', 'towel warmer', 'towel radiator', 'heated towel', 'полотенцесуш*']),
  R('Bathroom', 'Toilets & bidets', ['toilet', 'wc', 'bidet', 'urinal', 'унитаз*', 'биде', 'писсуар*', 'инсталляци*']),
  R('Bathroom', 'Bathtubs', ['bathtub', 'bath tub', 'jacuzzi', 'freestanding bath', 'ванна', 'ванны', 'ванну', 'джакузи']),
  R('Bathroom', 'Showers', ['shower', 'душ*']),
  R('Bathroom', 'Bathroom furniture', ['vanity', 'vanity unit', 'bathroom cabinet', 'bathroom furniture', 'мебель для ванн*', 'тумб* под раковин*']),
  R('Kitchen', 'Sinks', ['kitchen sink', 'мойк*']),
  R('Kitchen', 'Kitchen faucets', ['kitchen faucet', 'kitchen mixer', 'kitchen tap']),
  R('Bathroom', 'Washbasins', ['washbasin', 'wash basin', 'basin', 'sink', 'lavatory', 'раковин*', 'умывальник*']),
  R('Bathroom', 'Faucets & mixers', ['faucet', 'tap', 'mixer', 'смесител*', 'кран*']),
  R('Bathroom', 'Bathroom accessories', ['towel', 'soap', 'dispenser', 'toilet paper', 'bath accessories', 'bathroom accessories', 'полотенц*', 'мыльниц*', 'дозатор*']),
  // Kitchen
  R('Kitchen', 'Kitchen appliances', ['fridge', 'refrigerator', 'oven', 'hob', 'cooktop', 'stove', 'cooker', 'range hood', 'hood', 'extractor', 'microwave', 'dishwasher', 'coffee machine', 'coffee maker', 'espresso', 'kettle', 'toaster', 'blender', 'mixer kitchen', 'холодильник*', 'духов*', 'варочн*', 'вытяжк*', 'микроволн*', 'посудомоеч*', 'кофемашин*', 'чайник*', 'тостер*', 'плит*']),
  R('Kitchen', 'Tableware', ['tableware', 'dinnerware', 'plate', 'dish', 'cup', 'mug', 'cutlery', 'teapot', 'bowl', 'tray', 'serving set', 'tea set', 'посуд*', 'тарел*', 'чашк*', 'кружк*', 'бокал*', 'столов* прибор*', 'поднос*', 'сервиз*']),
  R('Kitchen', 'Food & drinks', ['food', 'fruit', 'bread', 'cake', 'drink', 'wine', 'bottle', 'vegetable', 'dessert', 'еда', 'фрукт*', 'хлеб*', 'напит*', 'бутылк*', 'вино', 'овощ*']),
  R('Kitchen', 'Kitchen sets', ['kitchen', 'кухн*', 'مطبخ']),
  // Technology
  R('Technology', 'TVs', ['tv', 'television', 'телевизор*']),
  R('Technology', 'PCs & electronics', ['computer', 'laptop', 'monitor', 'pc', 'imac', 'macbook', 'keyboard', 'printer', 'tablet', 'gaming console', 'компьютер*', 'ноутбук*', 'монитор*', 'принтер*']),
  R('Technology', 'Phones', ['phone', 'smartphone', 'iphone', 'телефон*']),
  R('Technology', 'Audio', ['speaker', 'audio', 'headphone', 'sound system', 'hi-fi', 'turntable', 'колонк*', 'акустик*', 'наушник*']),
  R('Technology', 'Household appliances', ['washing machine', 'washer', 'dryer', 'vacuum', 'air conditioner', 'conditioner', 'air purifier', 'heater', 'fan', 'стиральн*', 'пылесос*', 'кондиционер*', 'обогрев*', 'вентилятор*']),
  R('Technology', 'Sockets & switches', ['socket', 'switch', 'outlet', 'розетк*', 'выключател*']),
  // Decoration
  R('Decoration', 'Christmas & seasonal', ['christmas', 'xmas', 'new year', 'easter', 'halloween', 'новогод*', 'рождеств*', 'ёлк*', 'елк*']),
  R('Decoration', 'Clocks', ['clock', 'часы']),
  R('Decoration', 'Mirrors', ['mirror', 'зеркал*', 'مرآة', 'مراية']),
  R('Decoration', 'Curtains & blinds', ['curtain', 'drape', 'blind', 'roman blind', 'roller blind', 'штор*', 'занавес*', 'тюль', 'жалюзи', 'ستائر', 'ستارة']),
  R('Decoration', 'Carpets & rugs', ['rug', 'carpet', 'ковер', 'ковры', 'ковр*', 'коврик*', 'سجاد*']),
  R('Decoration', 'Pillows & throws', ['pillow', 'cushion', 'throw', 'blanket', 'bedding', 'подушк*', 'плед*', 'одеял*']),
  R('Decoration', 'Wall art & frames', ['frame', 'picture', 'painting', 'poster', 'wall art', 'artwork', 'canvas', 'картин*', 'постер*', 'рамк*', 'لوحة']),
  R('Decoration', '3D wall panels', ['3d panel', 'wall panel', 'acoustic panel', 'slat wall', 'стенов* панел*', '3д панел*']),
  R('Decoration', 'Mouldings & plaster', ['moulding', 'molding', 'cornice', 'stucco', 'ceiling rose', 'skirting', 'baseboard', 'плинтус*', 'молдинг*', 'лепнин*', 'карниз*']),
  R('Decoration', 'Vases', ['vase', 'ваз*']),
  R('Decoration', 'Books', ['book', 'magazine', 'книг*', 'журнал', 'журналы']),
  R('Decoration', 'Sculptures & figurines', ['sculpture', 'statue', 'figurine', 'bust', 'скульптур*', 'статуэтк*', 'фигурк*', 'бюст*', 'تمثال']),
  R('Decoration', 'Clothes & footwear', ['clothes', 'clothing', 'shoe', 'sneaker', 'handbag', 'bag', 'hat', 'jacket', 'hanger rail', 'одежд*', 'обув*', 'сумк*']),
  R('Decoration', 'Candles & aroma', ['candle', 'candlestick', 'candle holder', 'diffuser', 'свеч*', 'подсвечник*']),
  R('Decoration', 'Decorative sets', ['decorative set', 'decor set', 'decor', 'decoration', 'accessories set', 'accessories', 'декор*', 'декоративн* набор*', 'аксессуар*', 'ديكور']),
  // Plants
  R('Plants', 'Plant walls', ['green wall', 'plant wall', 'vertical garden', 'living wall', 'phytowall', 'фитостен*']),
  R('Plants', 'Bouquets & flowers', ['bouquet', 'flower', 'roses', 'tulip', 'orchid', 'букет*', 'цветы', 'цветок', 'цветами', 'ورد', 'زهور']),
  R('Plants', 'Trees', ['tree', 'palm', 'pine', 'birch', 'maple', 'oak tree', 'olive tree', 'дерево', 'деревья', 'пальм*', 'сосн*', 'берез*', 'شجر*', 'نخل*']),
  R('Plants', 'Bushes & shrubs', ['bush', 'shrub', 'hedge', 'boxwood', 'куст*']),
  R('Plants', 'Grass & ground cover', ['grass', 'lawn', 'moss', 'ground cover', 'трав*', 'газон*', 'мох']),
  R('Plants', 'Outdoor plants', ['outdoor plant', 'garden plant', 'flowerbed', 'flower bed', 'клумб*']),
  R('Plants', 'Indoor plants', ['plant', 'potted', 'pot plant', 'succulent', 'cactus', 'monstera', 'ficus', 'fern', 'olive', 'bonsai', 'растен*', 'кашпо', 'фикус*', 'кактус*', 'نبات*']),
  // Architecture & exterior
  R('Architecture & exterior', 'Playgrounds', ['playground', 'kompan', 'slide', 'climber', 'swing set', 'play tower', 'sandbox', 'детск* площадк*']),
  R('Architecture & exterior', 'Barbecue & grill', ['barbecue', 'bbq', 'grill', 'brazier', 'fire pit', 'fire bowl', 'мангал*', 'гриль']),
  R('Architecture & exterior', 'Outdoor furniture', ['outdoor', 'garden furniture', 'patio', 'sunbed', 'sun lounger', 'deck chair', 'parasol', 'umbrella', 'hammock', 'уличн* мебел*', 'шезлонг*', 'садов*', 'гамак*']),
  R('Architecture & exterior', 'Doors', ['door', 'двер*', 'باب', 'ابواب']),
  R('Architecture & exterior', 'Windows', ['window', 'окна', 'окно', 'окон', 'شباك', 'نافذة']),
  R('Architecture & exterior', 'Stairs', ['stair', 'staircase', 'лестниц*', 'درج']),
  R('Architecture & exterior', 'Fireplaces', ['fireplace', 'камин*', 'مدفأة']),
  R('Architecture & exterior', 'Radiators', ['radiator', 'радиатор*', 'батаре*']),
  R('Architecture & exterior', 'Railings & fences', ['railing', 'balustrade', 'handrail', 'fence', 'gate', 'забор*', 'огражден*', 'перил*', 'ворот*']),
  R('Architecture & exterior', 'Facade elements', ['facade', 'column', 'cladding', 'фасад*', 'колонн*']),
  R('Architecture & exterior', 'Landscape & paving', ['paving', 'gabion', 'pool', 'deck', 'pergola', 'gazebo', 'landscape', 'hardscape', 'stone wall', 'rock', 'stones', 'fountain', 'беседк*', 'бассейн*', 'камни', 'фонтан*', 'ландшафт*']),
  R('Architecture & exterior', 'Buildings', ['building', 'house', 'villa', 'cottage', 'skyscraper', 'tower', 'cabin', 'здани*', 'дом', 'домик*', 'коттедж*', 'مبنى', 'فيلا']),
  R('Architecture & exterior', 'Urban environment', ['street', 'urban', 'trash bin', 'bin', 'bus stop', 'road sign', 'traffic', 'hydrant', 'bike rack', 'урн*', 'остановк*']),
  // Transport
  R('Transport', 'Air transport', ['plane', 'airplane', 'aircraft', 'helicopter', 'drone', 'jet', 'самолет*', 'самолёт*', 'вертол*']),
  R('Transport', 'Water transport', ['boat', 'yacht', 'ship', 'vessel boat', 'катер*', 'яхт*', 'лодк*', 'корабл*']),
  R('Transport', 'Ground transport', ['car', 'truck', 'bus', 'bicycle', 'bike', 'motorcycle', 'motorbike', 'scooter', 'vehicle', 'tractor', 'tank', 'train', 'автомоб*', 'машин*', 'грузовик*', 'велосипед*', 'мотоцикл*', 'سيارة']),
  // Other models
  R('Other models', 'Billiards', ['billiard', 'snooker', 'pool table', 'бильярд*']),
  R('Other models', 'Sports & fitness', ['gym', 'fitness', 'treadmill', 'dumbbell', 'sport', 'ball', 'tennis', 'basketball', 'football', 'golf', 'training bench', 'тренажер*', 'тренажёр*', 'спорт*', 'гантел*']),
  R('Other models', 'Musical instruments', ['piano', 'guitar', 'drum', 'violin', 'musical instrument', 'пианино', 'рояль', 'гитар*', 'барабан*']),
  R('Other models', 'People & characters', ['people', 'person', 'man', 'woman', 'human', 'figure', 'character', 'girl', 'boy', 'mannequin', 'люди', 'человек*', 'девушк*', 'мужчин*', 'женщин*', 'манекен*']),
  R('Other models', 'Animals & creatures', ['animal', 'dog', 'cat', 'horse', 'bird', 'fish', 'creature', 'dinosaur', 'животн*', 'собак*', 'кошк*', 'птиц*']),
  R('Other models', 'Shops & retail', ['shop', 'store', 'retail', 'showroom', 'boutique', 'магазин*']),
  R('Other models', 'Restaurants & bars', ['restaurant', 'cafe', 'bar counter', 'reception counter', 'ресторан*', 'кафе']),
  R('Other models', 'Beauty salons', ['beauty salon', 'salon', 'barber', 'manicure', 'салон*', 'парикмахер*']),
  R('Other models', 'Weapons', ['weapon', 'gun', 'sword', 'rifle', 'pistol', 'оружи*']),
  R('Other models', 'Tools & hardware', ['tool', 'hardware', 'fitting', 'clamp', 'bolt', 'screw', 'инструмент*', 'фурнитур*']),
];

// Source categories (base catalogue and shared dictionary) → default placement when no keyword matches.
const MODEL_FALLBACK = {
  'Decor & Accessories': ['Decoration', 'Other decorative objects'], 'Decor': ['Decoration', 'Decorative sets'],
  'Lighting': ['Lighting', 'Other lighting'], 'Tables': ['Furniture', 'Tables'], 'Chairs & Stools': ['Furniture', 'Chairs'], 'Chairs': ['Furniture', 'Chairs'],
  'Sofas': ['Furniture', 'Sofas'], 'Armchairs': ['Furniture', 'Armchairs'], 'Wardrobes & Storage': ['Furniture', 'Wardrobes & cabinets'], 'Storage': ['Furniture', 'Wardrobes & cabinets'],
  'Bathrooms & Sanitary': ['Bathroom', 'Other bathroom'], 'Bathroom': ['Bathroom', 'Other bathroom'], 'Beds': ['Furniture', 'Beds'],
  'Indoor Plants': ['Plants', 'Indoor plants'], 'Plants': ['Plants', 'Indoor plants'], 'Trees & Vegetation': ['Plants', 'Outdoor plants'],
  'Rugs & Curtains': ['Decoration', 'Carpets & rugs'], 'Appliances & Electronics': ['Technology', 'Other technology'], 'Appliances': ['Technology', 'Other technology'],
  'Wall & Ceiling Elements': ['Architecture & exterior', 'Wall & ceiling elements'], 'Kitchens': ['Kitchen', 'Kitchen sets'], 'Kitchen': ['Kitchen', 'Kitchen sets'],
  'Doors & Windows': ['Architecture & exterior', 'Doors'], 'Vehicles': ['Transport', 'Ground transport'], 'Outdoor Furniture': ['Architecture & exterior', 'Outdoor furniture'],
  'Buildings & Facades': ['Architecture & exterior', 'Buildings'], 'Street Elements': ['Architecture & exterior', 'Urban environment'],
  'People': ['Other models', 'People & characters'], 'Landscape & Hardscape': ['Architecture & exterior', 'Landscape & paving'],
  'Play & sports': ['Other models', 'Sports & fitness'], 'Architectural Elements': ['Architecture & exterior', 'Wall & ceiling elements'],
  'Fixtures': ['Architecture & exterior', 'Wall & ceiling elements'],
};

// ---------- Other sections ----------
const SCENE_RULES = [
  R('Exterior scenes', 'Urban & cityscape', ['city', 'cityscape', 'urban', 'street', 'город*', 'улиц*']),
  R('Exterior scenes', 'Landscape & gardens', ['garden', 'landscape', 'park', 'backyard', 'courtyard', 'pool', 'forest', 'сад', 'двор*', 'ландшафт*', 'бассейн*']),
  R('Exterior scenes', 'Houses & villas', ['exterior', 'facade', 'villa', 'house', 'cottage', 'building', 'ruins', 'экстерьер*', 'фасад*', 'вилл*', 'коттедж*', 'дом']),
  R('Interior scenes', 'Kids rooms', ['kids', 'kid', 'children', 'child', 'nursery', 'baby', 'детск*']),
  R('Interior scenes', 'Bathrooms & spa', ['bathroom', 'bath', 'toilet', 'wc', 'spa', 'sauna', 'shower', 'ванн*', 'санузел', 'сауна', 'حمام']),
  R('Interior scenes', 'Bedrooms', ['bedroom', 'спальн*', 'غرفة نوم']),
  R('Interior scenes', 'Kitchens & dining', ['kitchen', 'dining', 'кухн*', 'столов*', 'مطبخ']),
  R('Interior scenes', 'Living rooms', ['living room', 'living', 'lounge', 'гостин*', 'зал', 'صالة']),
  R('Interior scenes', 'Offices & workspaces', ['office', 'workspace', 'study', 'coworking', 'meeting room', 'кабинет*', 'офис*']),
  R('Interior scenes', 'Hospitality & commercial', ['restaurant', 'cafe', 'bar', 'hotel', 'lobby', 'reception', 'shop', 'store', 'salon', 'clinic', 'gym', 'ресторан*', 'кафе', 'отел*', 'магазин*', 'салон*']),
  R('Interior scenes', 'Hallways & other rooms', ['hallway', 'corridor', 'entrance', 'wardrobe room', 'dressing room', 'прихож*', 'коридор*', 'гардеробн*']),
];
const MATERIAL_RULES = [
  R('Textures', 'Wall coverings', ['wallpaper', 'wall covering', 'обои', 'обоев']),
  R('Textures', 'Carpets & rugs', ['carpet', 'rug', 'ковер', 'ковр*', 'ковролин*']),
  R('Textures', 'Leather', ['leather', 'кож*']),
  R('Textures', 'Fabric', ['fabric', 'textile', 'linen', 'velvet', 'boucle', 'cotton', 'wool', 'ткан*', 'текстил*', 'бархат*', 'قماش']),
  R('Textures', 'Tile & mosaic', ['tile', 'mosaic', 'ceramic', 'porcelain', 'zellige', 'terrazzo', 'плитк*', 'мозаик*', 'керамогранит*']),
  R('Textures', 'Brick', ['brick', 'bricklaying', 'кирпич*', 'طوب']),
  R('Textures', 'Stone & marble', ['marble', 'stone', 'granite', 'travertine', 'onyx', 'slate', 'limestone', 'quartzite', 'мрамор*', 'камен*', 'гранит*', 'травертин*', 'оникс*', 'رخام', 'حجر']),
  R('Textures', 'Wood', ['wood', 'wooden', 'parquet', 'timber', 'laminate', 'oak', 'walnut', 'veneer', 'plank', 'bark', 'деревян*', 'дерево', 'паркет*', 'ламинат*', 'шпон*', 'خشب']),
  R('Textures', 'Concrete & plaster', ['concrete', 'plaster', 'cement', 'stucco', 'microcement', 'render', 'бетон*', 'штукатур*', 'микроцемент*']),
  R('Textures', 'Metal', ['metal', 'steel', 'iron', 'brass', 'copper', 'gold', 'aluminium', 'aluminum', 'rust', 'металл*', 'стал*', 'латун*', 'мед*']),
  R('Textures', 'Glass & liquid', ['glass', 'water', 'liquid', 'стекл*', 'вода']),
  R('Textures', 'Plastic & rubber', ['plastic', 'rubber', 'пластик*', 'резин*']),
  R('Textures', 'Ground & nature', ['grass', 'soil', 'ground', 'sand', 'gravel', 'asphalt', 'road', 'terrain', 'moss', 'mud', 'snow', 'leaves', 'земл*', 'песок', 'песк*', 'асфальт*', 'грунт*', 'трав*']),
  R('Textures', 'Floor coverings', ['floor', 'flooring', 'пол', 'напольн*']),
];
const HDRI_RULES = [
  R('HDRI', 'Interior & studio', ['interior', 'studio', 'room', 'indoor', 'интерьер*', 'студи*']),
  R('HDRI', 'Sunset & sunrise', ['sunset', 'sunrise', 'dusk', 'dawn', 'golden hour', 'evening', 'закат*', 'рассвет*', 'вечер*']),
  R('HDRI', 'Night', ['night', 'ночь', 'ночн*']),
  R('HDRI', 'Overcast & weather', ['overcast', 'cloudy', 'fog', 'foggy', 'rain', 'storm', 'snow', 'winter', 'пасмурн*', 'туман*', 'облачн*']),
  R('HDRI', 'Urban', ['city', 'urban', 'street', 'road', 'город*']),
  R('HDRI', 'Nature & landscape', ['forest', 'mountain', 'field', 'park', 'beach', 'nature', 'lake', 'meadow', 'desert', 'лес*', 'гор*', 'пол*']),
  R('HDRI', 'Clear sky & daylight', ['sky', 'sunny', 'clear', 'day', 'noon', 'daylight', 'небо', 'солн*']),
];
const REVIT_RULES = [
  R('Revit families', 'Lighting', ['lamp', 'light', 'pendant', 'sconce', 'chandelier', 'подвес*', 'светил*', 'люстр*', 'бра']),
  R('Revit families', 'Plants', ['plant', 'ivy', 'tree', 'растен*']),
  R('Revit families', 'Furniture', ['chair', 'sofa', 'table', 'bed', 'armchair', 'стул*', 'диван*', 'стол*']),
  R('Revit families', 'Storage', ['safe', 'cabinet', 'wardrobe', 'shelf', 'сейф*', 'шкаф*']),
  R('Revit families', 'Architectural elements', ['door', 'window', 'stair', 'railing', 'wall', 'двер*', 'окн*']),
];
const SOFTWARE_RULES = [
  R('Software', 'Asset libraries', ['asset library', 'asset browser', 'library', 'megascans', 'библиотек*']),
  R('Software', 'Rendering', ['corona', 'v-ray', 'vray', 'd5', 'lumion', 'enscape', 'twinmotion', 'unreal', 'keyshot', 'chaos', 'render', 'рендер*']),
  R('Software', 'CAD & BIM', ['autocad', 'revit', 'archicad', 'civil 3d', 'bim', 'cad']),
  R('Software', '3D modelling', ['3ds max', '3dsmax', 'max', 'blender', 'maya', 'cinema 4d', 'c4d', 'zbrush', 'rhino', 'rhinoartisan', 'sketchup', 'houdini', 'marvelous', 'substance', 'modeler', 'modeller']),
  R('Software', 'Image & video', ['photoshop', 'after effects', 'premiere', 'illustrator', 'topaz', 'davinci', 'lightroom', 'indesign']),
];
const PLUGIN_RULES = [
  R('Plugins & scripts', 'Scattering & procedural', ['forest pack', 'forestpack', 'railclone', 'scatter', 'tyflow', 'tyflow', 'phoenix', 'procedural', 'generator']),
  R('Plugins & scripts', 'Render plugins', ['corona', 'v-ray', 'vray', 'render', 'lighting', 'рендер*']),
  R('Plugins & scripts', 'Materials & textures tools', ['material', 'texture', 'shader', 'uv', 'uvw*', 'unwrap*', 'материал*', 'текстур*']),
  R('Plugins & scripts', 'Animation & simulation', ['animation', 'simulation', 'cloth', 'rig', 'physics', 'анимаци*']),
  R('Plugins & scripts', 'Modelling tools', ['modeling', 'modelling', 'modifier', 'boolean', 'spline', 'door', 'window', 'brush', 'моделир*']),
  R('Plugins & scripts', '3ds Max scripts', ['script', 'maxscript', 'скрипт*']),
];
const COURSE_RULES = [
  R('Courses', 'Unreal & real-time', ['unreal', 'twinmotion', 'lumion', 'd5', 'enscape', 'real time', 'realtime']),
  R('Courses', 'Corona & V-Ray rendering', ['corona', 'v-ray', 'vray', 'render', 'lighting', 'рендер*']),
  R('Courses', 'Blender', ['blender']),
  R('Courses', 'Revit & BIM', ['revit', 'bim', 'archicad', 'autocad']),
  R('Courses', 'SketchUp', ['sketchup']),
  R('Courses', 'Photoshop & post-production', ['photoshop', 'post production', 'postproduction', 'post-production', 'retouch']),
  R('Courses', 'Animation', ['animation', 'анимаци*']),
  R('Courses', '3ds Max modelling', ['3ds max', '3dsmax', 'modeling', 'modelling', 'моделир*']),
];

const SECTIONS = {
  model: { rules: MODEL_RULES, fallback: (cat) => MODEL_FALLBACK[cat] || ['Other models', 'Miscellaneous'] },
  collection: { rules: MODEL_RULES, fallback: (cat) => MODEL_FALLBACK[cat] || ['Other models', 'Miscellaneous'] },
  scene: { rules: SCENE_RULES, fallback: (cat, src) => /exterior/i.test(src + ' ' + cat) ? ['Exterior scenes', 'Other exterior'] : ['Interior scenes', 'Other interiors'] },
  material_texture: { rules: MATERIAL_RULES, fallback: () => ['Textures', 'Miscellaneous'] },
  hdri: { rules: HDRI_RULES, fallback: () => ['HDRI', 'Other panoramas'] },
  revit: { rules: REVIT_RULES, fallback: () => ['Revit families', 'Other families'] },
  app: { rules: SOFTWARE_RULES, fallback: () => ['Software', 'Other software'] },
  plugin_script: { rules: PLUGIN_RULES, fallback: () => ['Plugins & scripts', 'Other plugins'] },
  course: { rules: COURSE_RULES, fallback: () => ['Courses', 'Other courses'] },
  unknown: { rules: [], fallback: () => ['Unclassified', 'Needs review'] },
};

// Display order of groups and subcategories for menus.
const GROUP_ORDER = ['Furniture', 'Lighting', 'Decoration', 'Plants', 'Bathroom', 'Kitchen', 'Kids room', 'Technology', 'Architecture & exterior', 'Transport', 'Other models', 'Interior scenes', 'Exterior scenes', 'Textures', 'HDRI', 'Revit families', 'Software', 'Plugins & scripts', 'Courses', 'Unclassified'];
function treeOrder() {
  const order = GROUP_ORDER.map(group => ({ group, subs: [] }));
  const add = (g, s) => { let n = order.find(o => o.group === g); if (!n) order.push(n = { group: g, subs: [] }); if (s && !n.subs.includes(s)) n.subs.push(s); };
  for (const [section, def] of Object.entries(SECTIONS)) {
    for (const r of def.rules) add(r.group, r.sub);
  }
  for (const v of Object.values(MODEL_FALLBACK)) add(v[0], v[1]);
  for (const [g, s] of [['Decoration', 'Other decorative objects'], ['Technology', 'Other technology'], ['Bathroom', 'Other bathroom'], ['Other models', 'Miscellaneous'], ['Exterior scenes', 'Other exterior'], ['Interior scenes', 'Other interiors'], ['Textures', 'Miscellaneous'], ['HDRI', 'Other panoramas'], ['Revit families', 'Other families'], ['Software', 'Other software'], ['Plugins & scripts', 'Other plugins'], ['Courses', 'Other courses'], ['Courses', 'Needs type review'], ['Software', 'Needs type review'], ['Plugins & scripts', 'Needs type review'], ['Unclassified', 'Needs review']]) add(g, s);
  return order;
}

const clean = s => String(s ?? '').normalize('NFKC').replace(/[_]+/g, ' ').replace(/@\S+/g, ' ').replace(/\bpro 3dsky\b/gi, ' ');
const IDLIKE = /^\s*\d{5,10}[\s.]+[0-9a-f]{8,20}\s*$/i;

/**
 * @param {{section:string, name?:string, tags?:string[], sourceCategory?:string, category?:string, caption?:string, filenames?:string[]}} r
 * @returns {{group:string, sub:string, evidence:string}}
 */
// Type sanity: records typed as course/app/plugin by the source but with no such wording are flagged, not retyped.
const TYPE_EVIDENCE = {
  course: /course|tutorial|lesson|masterclass|training|webinar|magazine|issue|lecture|курс|урок|обучени/i,
  app: /software|installer|setup|\bv?\d+(\.\d+)+\b|20\d\d|for (windows|mac|rhino|sketchup|max|revit)|portable|x64|app\b|suite|studio|library|action|preset|engine|editor|viewer|converter/i,
  plugin_script: /plugin|plug-in|script|tool|add-?on|generator|panel|brush|bridge|kit\b|modifier|extension|pack|rig|material|shader|for (rhino|sketchup|max|3ds|blender|cinema|maya|nuke|unreal|photoshop)/i,
};

function classifyTree(r) {
  const def = SECTIONS[r.section] || SECTIONS.model;
  const fields = [
    ['title', IDLIKE.test(r.name || '') || /^unnamed/i.test(r.name || '') ? '' : clean(r.name)],
    ['tags', clean((r.tags || []).join(' · '))],
    ['caption', clean(String(r.caption || '').slice(0, 400) + ' ' + (r.filenames || []).join(' '))],
  ];
  const all = fields.map(f => f[1]).join(' ');
  const typeRx = TYPE_EVIDENCE[r.section];
  if (typeRx && all.trim() && !typeRx.test(all)) {
    const label = { course: 'Courses', app: 'Software', plugin_script: 'Plugins & scripts' }[r.section];
    const hint = classifyTree({ ...r, section: 'model' });
    return { group: label, sub: 'Needs type review', evidence: `typed “${r.section}” by the source without ${r.section === 'course' ? 'course' : 'software'} wording; looks like ${hint.group} › ${hint.sub} (${hint.evidence})` };
  }
  if (r.section === 'unknown') {
    for (const section of ['material_texture', 'model']) {
      const s = classifyTree({ ...r, section });
      if (!/no keyword match/.test(s.evidence)) return { group: 'Unclassified', sub: 'Needs review', evidence: `suggested ${s.group} › ${s.sub} (${s.evidence})` };
    }
  }
  for (const [field, text] of fields) {
    if (!text.trim()) continue;
    for (const rule of def.rules) {
      const m = rule.re.exec(text);
      if (m) return { group: rule.group, sub: rule.sub, evidence: `${field}: “${m[0].trim()}”` };
    }
  }
  const [group, sub] = def.fallback(r.category || '', r.sourceCategory || '');
  return { group, sub, evidence: `source category: “${r.category || r.sourceCategory || 'none'}” (no keyword match)` };
}

module.exports = { VERSION, classifyTree, treeOrder, SECTIONS, MODEL_RULES, MATERIAL_RULES, SCENE_RULES };

if (require.main === module) {
  const assert = require('node:assert/strict');
  const t = (r, g, s) => { const x = classifyTree(r); assert.deepEqual([x.group, x.sub], [g, s], JSON.stringify(r) + ' → ' + JSON.stringify(x)); console.log('ok ', (r.name || r.tags?.join(',') || r.category).padEnd(40), '→', g, '›', s, '·', x.evidence); };
  t({ section: 'model', name: 'White Coffee Table', category: 'Wardrobes & Storage' }, 'Furniture', 'Coffee & side tables');
  t({ section: 'model', name: 'Журнальный столик Loft', category: 'Tables' }, 'Furniture', 'Coffee & side tables');
  t({ section: 'model', name: 'Round Wall Light', category: 'Lighting' }, 'Lighting', 'Wall lights');
  t({ section: 'model', name: 'Люстра Baroque', category: 'Lighting' }, 'Lighting', 'Pendant lights');
  t({ section: 'model', name: 'Stainless Steel Hood', category: 'Appliances & Electronics' }, 'Kitchen', 'Kitchen appliances');
  t({ section: 'model', name: 'Cream Kids Tricycle', category: 'Vehicles' }, 'Kids room', 'Toys');
  t({ section: 'model', name: 'Window Seat And Cushions 3D Model', category: 'Doors & Windows' }, 'Furniture', 'Other soft seating');
  t({ section: 'model', name: 'Bar stool Hay', category: 'Chairs & Stools' }, 'Furniture', 'Bar stools');
  t({ section: 'model', name: '6138698 65B78Dde6E945', tags: ['подвес', 'Освещение'], category: 'Lighting' }, 'Lighting', 'Pendant lights');
  t({ section: 'model', name: '2397450 5C952Bfe8A439', tags: [], category: 'Decor & Accessories' }, 'Decoration', 'Other decorative objects');
  t({ section: 'model', name: 'كرسي خشبي', category: '' }, 'Furniture', 'Chairs');
  t({ section: 'model', name: 'Training bench and dumbbells', category: 'Play & sports' }, 'Other models', 'Sports & fitness');
  t({ section: 'material_texture', name: 'Cracked marble slab', category: 'Materials & Textures' }, 'Textures', 'Stone & marble');
  t({ section: 'hdri', name: 'Sunset Mountain Sky Panorama', category: 'HDRI' }, 'HDRI', 'Sunset & sunrise');
  t({ section: 'scene', name: 'Glass Sauna Room', category: 'Interior Scene' }, 'Interior scenes', 'Bathrooms & spa');
  t({ section: 'scene', name: 'Tropical Villa with Pool', category: 'Exterior Scene' }, 'Exterior scenes', 'Landscape & gardens');
  t({ section: 'plugin_script', name: 'Auto UVWmap Script', category: 'Plugins & Add-ons' }, 'Plugins & scripts', 'Materials & textures tools');
  t({ section: 'app', name: 'Enscape 4.9 Asset Library', category: '3D Software' }, 'Software', 'Asset libraries');
  t({ section: 'course', name: 'Unreal Engine 5 Movie Course', category: 'Courses & Tutorials' }, 'Courses', 'Unreal & real-time');
  t({ section: 'revit', name: 'TAISHA pendant fixtures', category: 'Lighting' }, 'Revit families', 'Lighting');
}
