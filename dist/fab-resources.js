(() => {
  const list = document.getElementById('fabResourceList');
  if (!list) return;

  const fragment = '#quixel';
  const heading = document.getElementById('quixel');
  const sectionLink = document.querySelector('a[href="#quixel"]');
  const collectionsTab = document.querySelector('button[data-view="collections"]');
  function openQuixel() {
    collectionsTab.click();
    heading.focus({ preventScroll: true });
    heading.scrollIntoView({ block: 'start' });
  }
  sectionLink.addEventListener('click', event => {
    if (location.hash === fragment && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey) {
      event.preventDefault();
      openQuixel();
    }
  });
  window.addEventListener('hashchange', event => {
    if (location.hash === fragment) openQuixel();
    else if (!location.hash && new URL(event.oldURL).hash === fragment) {
      document.querySelector('button[data-view="browse"]').click();
    }
  });
  document.addEventListener('click', event => {
    if (location.hash === fragment && event.target.closest('[data-section], [data-view="browse"], [data-view="favourites"], [data-collection]')) {
      history.replaceState(history.state, '', location.pathname + location.search);
    }
  });
  if (location.hash === fragment) openQuixel();

  const typeLabels = { model: '3D model', material_texture: 'Material', scene: 'Scene' };
  const element = (tag, className, text) => {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text) node.textContent = text;
    return node;
  };

  function listingCard(item) {
    const card = element('article', 'fab-resource');
    if (/^https:\/\/media\.fab\.com\/image_previews\//.test(item.preview || '')) {
      const image = element('img', 'fab-preview');
      image.loading = 'lazy';
      image.decoding = 'async';
      image.alt = '';
      image.referrerPolicy = 'no-referrer';
      image.addEventListener('error', () => image.remove(), { once: true });
      image.src = item.preview;
      card.append(image);
    }
    const heading = element('h3');
    const link = element('a', 'fab-heading', item.title);
    link.href = item.url;
    link.target = '_blank';
    link.rel = 'noopener noreferrer';
    heading.append(link);
    const kind = element('p', 'fab-kind', [typeLabels[item.assetType], item.category].filter(Boolean).join(' · '));
    const formats = element('p', 'fab-formats', item.formats.join(' · '));
    const checked = element('p', 'fab-footer', `${item.priceLabel} at last check, ${item.priceCheckedAt} · the live Fab listing is authoritative`);
    const states = element('p', 'fab-states', `Licence: ${item.license || 'unknown — shown on Fab'} · Studio account: ${item.accountEntitlement && item.accountEntitlement !== 'unknown' ? item.accountEntitlement : 'unknown'} · On disk: not mapped`);
    const action = element('a', 'fab-action', 'Open Fab listing ↗');
    action.href = item.url;
    action.target = '_blank';
    action.rel = 'noopener noreferrer';
    card.append(kind, heading, element('p', 'fab-description', item.description), formats, checked, states, action);
    return card;
  }

  async function loadResources() {
    const response = await fetch('fab-resources.json');
    if (!response.ok) throw new Error('Unable to load Fab listings');
    const catalogue = await response.json();
    const listings = catalogue.items.filter(item =>
      item.publisher === 'Quixel Megascans' && item.priceLabel === 'Free' &&
      /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(item.id) &&
      item.url === 'https://www.fab.com/listings/' + item.id
    );
    const label = element('label', 'field-label', 'Search Quixel listings');
    const search = element('input');
    search.type = 'search';
    search.placeholder = 'Search listings, categories or formats';
    search.setAttribute('aria-controls', list.id);
    label.append(search);
    const terms = element('p', 'local-help', 'Open a listing on Fab for current pricing and licence terms. Check My Library in your Epic account for acquisitions.');
    const status = element('p', 'local-help');
    status.setAttribute('role', 'status');
    list.before(terms, label, status);

    function render() {
      const query = search.value.toLowerCase().trim().split(/\s+/).filter(Boolean);
      const matches = listings.filter(item => {
        const text = [item.title, item.id, typeLabels[item.assetType], item.category, item.description, ...item.formats].join(' ').toLowerCase();
        return query.every(word => text.includes(word));
      });
      list.replaceChildren(...matches.map(listingCard));
      status.textContent = matches.length === 0 ? 'No matching Fab listings.' :
        `${matches.length} linked ${matches.length === 1 ? 'listing' : 'listings'}`;
    }
    search.addEventListener('input', render);
    render();
  }

  loadResources().catch(() => {
    list.textContent = 'Individual listings could not load. Use the seller link above to browse on Fab.';
  });
})();
