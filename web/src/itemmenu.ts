// "Open in Radarr/Sonarr" in Jellyfin's own item menu (the "…" on a details page or on a poster), for admins.
// The item is noted when its menu button is pressed; when Jellyfin's action sheet opens, the entries are added.
import * as api from './api';
import { h, icon } from './dom';
import { externalUrl } from './page';
import * as store from './store';

const TYPES = new Set(['Movie', 'Series', 'Season', 'Episode']);
const cache = new Map<string, Promise<api.ItemLinks | null | 'denied'>>();
let denied = false;
let pending: { id: string; at: number; links: Promise<api.ItemLinks | null | 'denied'> } | null = null;

/** The item a pressed menu button belongs to: a poster card's data-id, or the details page's id. */
export function itemFor(target: Element, hash = location.hash): string | null {
  const button = target.closest('button[data-action="menu"], .btnMoreCommands, .btnCardOptions');
  if (!button) return null;
  const card = button.closest<HTMLElement>('[data-id][data-type]');
  if (card) return TYPES.has(card.dataset.type ?? '') ? card.dataset.id ?? null : null;
  if (button.classList.contains('btnMoreCommands')) {
    const m = /[?&]id=([0-9a-f]{32}|[0-9a-f-]{36})(?:&|$)/i.exec(hash);
    return m?.[1] ?? null;
  }
  return null;
}

function lookup(id: string): Promise<api.ItemLinks | null | 'denied'> {
  let p = cache.get(id);
  if (!p) {
    p = api.arrLink(id).catch(() => null);
    cache.set(id, p);
    window.setTimeout(() => cache.delete(id), 60_000);
  }
  return p;
}

function entry(text: string, iconName: string, link: string): HTMLElement {
  const b = h('button', { class: 'listItem listItem-button actionSheetMenuItem emby-button jdp-arr-entry', attrs: { type: 'button', 'data-id': 'jdp-arr' } },
    icon(iconName, 'actionsheetMenuItemIcon listItemIcon listItemIcon-transparent'),
    h('div', { class: 'listItemBody actionsheetListItemBody' }, h('div', { class: 'listItemBodyText actionSheetItemText', text })));
  // Jellyfin closes the sheet on any entry click; an unknown data-id does nothing there.
  b.addEventListener('click', () => { if (externalUrl(link)) window.open(link, '_blank', 'noopener,noreferrer'); });
  return b;
}

/** Adds the entries to an open action sheet. */
export function addEntries(sheet: Element, links: api.ItemLinks): void {
  const scroller = sheet.querySelector('.actionSheetScroller');
  if (!scroller || scroller.querySelector('.jdp-arr-entry')) return;
  if (!externalUrl(links.Page) || !externalUrl(links.Activity)) return;
  scroller.append(h('div', { class: 'actionsheetDivider' }),
    entry(`Open in ${links.App}`, 'open_in_new', links.Page),
    entry(`${links.App} activity`, 'list', links.Activity));
}

export function start(): void {
  document.addEventListener('click', e => {
    if (denied || store.current()?.IsAdmin === false || !(e.target instanceof Element)) return;
    const id = itemFor(e.target);
    if (id) pending = { id, at: Date.now(), links: lookup(id) };
  }, true);
  new MutationObserver(records => {
    const p = pending;
    if (!p || Date.now() - p.at > 3000) return;
    for (const r of records) {
      for (const n of Array.from(r.addedNodes)) {
        // Jellyfin puts the sheet inside a dialog container it appends to the body
        const sheet = n instanceof Element ? (n.classList.contains('actionSheet') ? n : n.querySelector('.actionSheet')) : null;
        if (!sheet) continue;
        pending = null;
        void p.links.then(links => {
          if (links === 'denied') { denied = true; return; }
          if (links && sheet.isConnected) addEntries(sheet, links);
        });
        return;
      }
    }
  }).observe(document.body, { childList: true, subtree: true });
}
