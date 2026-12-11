// "Downloads" in the Jellyfin sidebar, with the number of active items.
import { h, icon } from './dom';
import { pageHref } from './page';
import * as store from './store';

const NAV = 'jdp-nav';
let countText = '';

function pluginPagesLoaded(): boolean {
  return document.querySelector('script[src*="PluginPages/inject.js"]') !== null;
}

/** 12.x desktop layout: the library links in the top app bar. */
function ensureAppBar(): void {
  const stacks = Array.from(document.querySelectorAll<HTMLElement>('header .MuiToolbar-root .MuiStack-root'));
  const stack = stacks.find(st => st.querySelector(':scope > a[href^="#/movies"], :scope > a[href^="#/tv"], :scope > a[href*="favorites"]'));
  if (!stack || stack.querySelector(`:scope > .${NAV}`)) return;
  const sample = stack.querySelector<HTMLAnchorElement>(':scope > a[href^="#/"]:last-of-type');
  const iconSample = sample?.querySelector('.MuiButton-startIcon');
  const link = h('a', { class: `${sample?.className ?? ''} ${NAV} jdp-nav-bar`.trim(), attrs: { href: pageHref() } },
    h('span', { class: iconSample?.className ?? 'MuiButton-startIcon' }, icon('download', 'jdp-nav-icon')),
    'Downloads',
    h('span', { class: 'jdp-count', text: countText }));
  stack.append(link);
}

/** 12.x phone layout: the React drawer, mounted each time it opens. Copies its own Favorites row. */
function ensureMuiDrawer(): void {
  for (const list of Array.from(document.querySelectorAll<HTMLElement>('.MuiDrawer-root ul.MuiList-root'))) {
    if (!list.querySelector('a[href="#/home"]') || list.querySelector(`.${NAV}`)) continue;
    const sample = list.querySelector('a[href^="#/home?tab="]')?.closest('li') ?? list.lastElementChild;
    if (!(sample instanceof HTMLElement)) continue;
    const li = sample.cloneNode(true) as HTMLElement;
    const a = li.querySelector('a');
    if (!a) continue;
    a.setAttribute('href', pageHref());
    a.classList.add(NAV);
    a.addEventListener('click', () => {
      // the native entries close the drawer; do the same (MUI's modal closes on Escape)
      // after this click has finished: MUI ignores an Escape sent from inside the click
      const root = li.closest<HTMLElement>('.MuiDrawer-root');
      const paper = root?.querySelector<HTMLElement>('.MuiDrawer-paper') ?? root;
      window.setTimeout(() => paper?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', code: 'Escape', bubbles: true })), 0);
    });
    const iconBox = li.querySelector('.MuiListItemIcon-root');
    if (iconBox) iconBox.replaceChildren(icon('download'));
    const text = li.querySelector('.MuiListItemText-primary') ?? li.querySelector('.MuiListItemText-root span');
    if (text) text.replaceChildren('Downloads', h('span', { class: 'jdp-count', text: countText }));
    list.append(li);
  }
}

export function ensure(): void {
  if (!pluginPagesLoaded()) return;
  ensureAppBar();
  ensureMuiDrawer();
  const drawer = document.querySelector<HTMLElement>('.mainDrawer-scrollContainer');
  if (!drawer || drawer.querySelector(`.${NAV}`)) return;
  const slot = drawer.querySelector('.customMenuOptions') ?? drawer.querySelector('.libraryMenuOptions');
  if (!slot) return;
  const link = h('a', { class: `navMenuOption lnkMediaFolder emby-button ${NAV}`, attrs: { href: pageHref() } },
    icon('download', 'navMenuOptionIcon'),
    h('span', { class: 'navMenuOptionText', text: 'Downloads' }),
    h('span', { class: 'jdp-count', text: countText, attrs: { 'aria-label': countText ? `${countText} active` : undefined } }));
  if (slot.classList.contains('customMenuOptions')) slot.prepend(link);
  else slot.before(link);
}

export function start(): void {
  store.onCount(n => {
    countText = n > 0 ? String(n) : '';
    for (const el of Array.from(document.querySelectorAll<HTMLElement>(`.${NAV} .jdp-count`))) {
      el.textContent = countText;
      if (countText) el.setAttribute('aria-label', `${countText} active`);
      else el.removeAttribute('aria-label');
    }
  });
}
