import * as api from './api';
import { confirmDialog, folderDialog, moreMenu, toast, type MenuEntry } from './dialogs';
import { clear, h, icon } from './dom';
import * as f from './format';
import * as libscan from './libscan';
import * as push from './push';
import { fitHeads, pillsBefore, quick, slidePills } from './quick';
import * as store from './store';
import type { Card, ItemsResponse } from './types';

export { moreMenu, confirmDialog } from './dialogs';

const TABS = [
  { id: 'Active', label: 'Active' },
  { id: 'Requested', label: 'Requested' },
  { id: 'Waiting', label: 'Waiting' },
  { id: 'Ready', label: 'Ready' },
] as const;

type TabId = (typeof TABS)[number]['id'];

type Scope = 'all' | 'mine' | 'others';
interface View {
  alerts?: HTMLElement;
  scans?: libscan.LibraryScans;
  tab: TabId;
  mine: Scope | null;
  open: Set<string>;
  /** Card key → label of the button whose action runs. */
  busy: Map<string, string>;
  /** Card key → error of its last action (kept until the next action), and the bulk result. */
  notes: Map<string, { ok: boolean; text: string }>;
  /** Card key → the tab it was on when an action on it succeeded, until the next data shows where it went. */
  moved: Map<string, { tab: string; until: number }>;
  focusKey: string | null;
  calendar: string | null;
}

export const PAGE_URL = '/DownloadProgress/Web/Page';

export function pageHref(cardKey?: string): string {
  return `#/userpluginsettings.html?pageUrl=${PAGE_URL}${cardKey ? `&card=${encodeURIComponent(cardKey)}` : ''}`;
}

/** Mounts the page into its host element; returns an unmount function. */
export function mount(root: HTMLElement): () => void {
  const view: View = { tab: 'Active', mine: null, open: new Set(), busy: new Map(), notes: new Map(), moved: new Map(), focusKey: null, calendar: null };
  const params = new URLSearchParams(location.hash.split('?')[1] ?? '');
  view.focusKey = params.get('card');
  view.alerts = push.control();
  root.classList.add('jdp-page');
  let last: ItemsResponse | null = null;

  const render = (s: ItemsResponse): void => {
    last = s;
    view.calendar = s.CalendarUrl ?? null;
    if (s.IsAdmin && !view.scans) view.scans = libscan.create();
    if (view.focusKey) {
      const target = s.Items.find(c => c.Key === view.focusKey);
      if (target) {
        view.tab = target.Tab;
        if (view.mine !== 'all') view.mine = target.Mine ? 'mine' : 'others';
      }
    }
    tellMoves(s, view);
    draw(root, s, view, () => last && render(last));
    if (view.focusKey) {
      const el = byKey(root.querySelector('.jdp-cards'), view.focusKey);
      if (el) {
        el.scrollIntoView({ block: 'center' });
        el.classList.add('jdp-focus');
        view.focusKey = null;
      }
    }
  };

  const unsub = store.subscribe(render);
  const unwatch = store.watch(() => root.isConnected && !root.closest('.hide'));
  const onResize = (): void => fitHeads(root);
  window.addEventListener('resize', onResize);
  if (!store.current()) draw(root, null, view, () => undefined);
  return () => {
    unsub();
    unwatch();
    view.scans?.stop();
    window.removeEventListener('resize', onResize);
  };
}

/** "X moved to Waiting." for a card that left its tab because of an action here. */
function tellMoves(s: ItemsResponse, view: View): void {
  const now = Date.now();
  for (const [key, m] of view.moved) {
    const c = s.Items.find(x => x.Key === key);
    if (!c || now > m.until) { view.moved.delete(key); continue; }
    if (c.Tab !== m.tab) {
      view.moved.delete(key);
      toast(`${f.title(c)} moved to ${TABS.find(t => t.id === c.Tab)?.label ?? c.Tab}.`);
    }
  }
}

function byKey(list: Element | null, key: string): HTMLElement | null {
  for (const el of Array.from(list?.children ?? [])) if ((el as HTMLElement).dataset.key === key) return el as HTMLElement;
  return null;
}

/** What a card shows apart from its moving numbers; a change rebuilds the card. */
function cardSig(c: Card, view: View): string {
  const { Progress: _p, LeftBytes: _l, EtaSeconds: eta, Episodes: eps, ...rest } = c;
  return JSON.stringify([rest, eta == null, eps?.map(e => [e.Number, e.State]), view.open.has(c.Key), view.busy.get(c.Key), view.notes.get(c.Key), view.calendar]);
}

/** Updates only the moving numbers of a card that is already on screen. */
function patchCard(el: HTMLElement, c: Card): void {
  setBar(el.querySelector('.jdp-card-body > .jdp-bar'), c.Step === 'Ready' ? 1 : c.Progress);
  const note = el.querySelector('.jdp-card-note');
  const text = f.cardNote(c);
  if (note && text) note.textContent = text;
  const size = el.querySelector('.jdp-size');
  const sizeText = f.sizeLine(c);
  if (size && sizeText) size.textContent = sizeText;
  for (const ep of Array.from(el.querySelectorAll<HTMLElement>('.jdp-episode-list li[data-ep]'))) {
    const e = c.Episodes?.find(x => String(x.Number) === ep.dataset.ep);
    const st = ep.querySelector('.jdp-ep-state');
    if (e && st) st.textContent = f.episodeState(e);
  }
}

/** The cards of a tab in their sections: [section title or null, cards]. */
export function sections(tab: TabId, list: Card[]): [string | null, Card[]][] {
  const out: [string | null, Card[]][] = [];
  const add = (label: string | null, group: Card[]): void => { if (group.length) out.push([label, group]); };
  if (tab === 'Requested') {
    add('Needs approval', list.filter(c => c.Step === 'PendingApproval'));
    add('Not searching', list.filter(c => c.Step !== 'PendingApproval'));
  } else if (tab === 'Waiting') {
    // next release first; titles without a date below (next try first, on hold last)
    const ms = (d?: string | null): number => { const t = d ? Date.parse(d) : NaN; return Number.isNaN(t) ? Infinity : t; };
    const dated = list.filter(c => !c.OnHold && f.date(c.ExpectedRelease)).sort((a, b) => ms(a.ExpectedRelease) - ms(b.ExpectedRelease));
    const undated = list.filter(c => !dated.includes(c)).sort((a, b) => Number(!!a.OnHold) - Number(!!b.OnHold) || ms(a.RetryAt) - ms(b.RetryAt));
    add('By release date', dated);
    add('No release date yet', undated);
  } else if (tab === 'Active') {
    const nf = list.filter(f.notFound);
    add(null, list.filter(c => !f.notFound(c)));
    add(`Not found`, nf);
  } else {
    add(null, list);
  }
  return out;
}

function draw(root: HTMLElement, s: ItemsResponse | null, view: View, redraw: () => void): void {
  if (s) {
    const mineCount = s.Items.filter(c => c.Mine).length;
    const scoped = inScope(s, view);
    const list = scoped.filter(c => c.Tab === view.tab);
    const frame = JSON.stringify([s.IsAdmin, s.Unavailable, view.tab, view.mine, mineCount, s.Items.length, view.notes.get(BULK)?.text ?? '', bulkCounts(s.Items, view.tab),
      TABS.map(t => scoped.filter(c => c.Tab === t.id).length), sections(view.tab, list).map(([l, g]) => [l, g.map(c => c.Key)])]);
    if (root.dataset.frame === frame) {
      const ul = root.querySelector<HTMLElement>('.jdp-cards');
      const swapped: HTMLElement[] = [];
      const old: HTMLElement[] = [];
      for (const c of list) {
        const el = byKey(ul, c.Key);
        if (!el) continue;
        const sig = cardSig(c, view);
        if (el.dataset.sig === sig) patchCard(el, c);
        else old.push(el);
      }
      if (old.length) {
        const before = pillsBefore(old);
        for (const el of old) {
          const c = list.find(x => x.Key === el.dataset.key);
          if (!c) continue;
          const next = card(c, s.IsAdmin, view, redraw);
          el.replaceWith(next);
          swapped.push(next);
        }
        fitHeads(root);
        slidePills(swapped, before);
      }
      return;
    }
    root.dataset.frame = frame;
  }

  const before = pillsBefore(Array.from(root.querySelectorAll<HTMLElement>('.jdp-card[data-key]')));
  clear(root);
  root.append(h('h1', { class: 'jdp-heading', text: 'Downloads' }));
  if (view.alerts) root.append(view.alerts);
  if (view.scans && s?.IsAdmin) {
    view.alerts?.append(view.scans.menu);
    root.append(view.scans.chips);
  }
  if (!s) {
    root.append(h('p', { class: 'fieldDescription', text: 'Loading…' }));
    return;
  }

  if (s.Unavailable.length > 0) {
    root.append(h('p', { class: 'jdp-notice', attrs: { role: 'status' } }, icon('warning'),
      s.IsAdmin ? ` Not reachable right now: ${s.Unavailable.join(', ')}. Cards show the last known state.`
        : ' Some services are not reachable right now. Cards show the last known state.'));
  }

  // Normal users see only their own requests here; everyone's titles still show on posters and the home row.
  const mineCount = s.Items.filter(c => c.Mine).length;
  const scoped = inScope(s, view);

  const tabs = h('div', { class: 'jdp-tabs', attrs: { role: 'tablist', 'aria-label': 'Download status' } });
  for (const t of TABS) {
    const n = scoped.filter(c => c.Tab === t.id).length;
    const selected = view.tab === t.id;
    tabs.append(h('button', {
      class: `emby-button jdp-pill${selected ? ' jdp-pill-on' : ''}`,
      text: `${t.label} (${n})`,
      attrs: { type: 'button', role: 'tab', 'aria-selected': String(selected) },
      on: { click: () => { view.tab = t.id; delete root.dataset.frame; redraw(); } },
    }));
  }

  const scope = h('div', { class: 'jdp-scope', attrs: { role: 'group', 'aria-label': 'Whose requests' } });
  for (const [mine, label] of [['all', `All (${s.Items.length})`], ['mine', `Mine (${mineCount})`], ['others', `Others (${s.Items.length - mineCount})`]] as const) {
    scope.append(h('button', {
      class: `emby-button jdp-pill jdp-pill-small${view.mine === mine ? ' jdp-pill-on' : ''}`,
      text: label,
      attrs: { type: 'button', 'aria-pressed': String(view.mine === mine) },
      on: { click: () => { view.mine = mine; delete root.dataset.frame; redraw(); } },
    }));
  }

  const bulk = s.IsAdmin ? bulkMenu(s, view, redraw) : null;
  root.append(s.IsAdmin ? h('div', { class: 'jdp-toolbar' }, tabs, h('div', { class: 'jdp-toolbar-end' }, scope, bulk, settingsLink())) : h('div', { class: 'jdp-toolbar' }, tabs));
  const bulkNote = view.notes.get(BULK);
  if (bulkNote) root.append(h('p', { class: `jdp-result ${bulkNote.ok ? 'jdp-ok' : 'jdp-fail'}`, text: bulkNote.text, attrs: { role: 'status' } }));

  const list = scoped.filter(c => c.Tab === view.tab);
  if (list.length === 0) {
    root.append(h('p', { class: 'jdp-empty fieldDescription', text: emptyText(view.tab, view.mine) }));
    return;
  }

  const ul = h('ul', { class: 'jdp-cards' });
  for (const [label, group] of sections(view.tab, list)) {
    if (label) ul.append(h('li', { class: 'jdp-group', attrs: { role: 'presentation' } }, h('h3', { class: 'jdp-group-title', text: `${label} (${group.length})` })));
    for (const c of group) ul.append(card(c, s.IsAdmin, view, redraw));
  }
  root.append(ul);
  fitHeads(root);
  slidePills(Array.from(ul.querySelectorAll<HTMLElement>('.jdp-card[data-key]')), before);
}

const BULK = '__bulk';

/** Admins only: the plugin's settings page in one click. */
export const SETTINGS_HREF = '#/configurationpage?name=Download%20Progress';
export function settingsLink(): HTMLElement {
  return h('a', {
    class: 'emby-button button-flat jdp-more-toggle jdp-settings-link',
    attrs: { href: SETTINGS_HREF, title: 'Download Progress settings', 'aria-label': 'Download Progress settings' },
  }, icon('settings'));
}

/** Bulk counts as the server will pick them (all users' cards, not only the shown scope). */
export function bulkCounts(items: Card[], tab: TabId): { search: number; approve: number; remove: number } {
  return {
    remove: tab === 'Requested' ? removable(items).length : 0,
    search: tab === 'Active' || tab === 'Waiting' ? items.filter(c => c.Tab === tab && ['Searching', 'WaitingForRelease'].includes(c.Step) && !f.notSearched(c)).length : 0,
    approve: tab === 'Requested' ? items.filter(c => c.Step === 'PendingApproval').length : 0,
  };
}

/** "Not searching" cards whose requests "Remove all requests" deletes (the server picks the same ones). */
export function removable(items: Card[]): Card[] {
  return items.filter(c => c.Tab === 'Requested' && c.Step !== 'PendingApproval' && f.notSearched(c) && c.Attention !== 'NotMonitored' && !c.ArrOnly);
}

function bulkMenu(s: ItemsResponse, view: View, redraw: () => void): HTMLElement | null {
  const n = bulkCounts(s.Items, view.tab);
  const go = (act: 'SearchAgain' | 'Approve' | 'RemoveRequest', ask: string, risky?: { risk: 'danger'; label: string }): void => {
    void confirmDialog(ask, risky).then(async yes => {
      if (!yes) return;
      view.notes.set(BULK, { ok: true, text: 'Working…' });
      redraw();
      const r = await api.bulk(act, view.tab).catch(() => ({ Ok: false, Message: 'The server did not answer.' }));
      view.notes.set(BULK, { ok: r.Ok, text: r.Ok ? `Done: ${r.Message}` : `Failed: ${r.Message}` });
      window.setTimeout(() => { view.notes.delete(BULK); redraw(); }, 10000);
      redraw();
      store.kick();
    });
  };
  const entries: MenuEntry[] = [];
  if (n.search > 0) entries.push({ text: `Search again for all (${n.search})`, run: () => go('SearchAgain', `Ask Radarr/Sonarr to search again for all ${n.search} titles on this tab (everyone's)?`) });
  if (n.approve > 0) entries.push({ text: `Approve all (${n.approve})`, run: () => go('Approve', `Approve all ${n.approve} pending requests (everyone's)?`) });
  if (n.remove > 0) {
    const names = removable(s.Items).map(c => `• ${f.title(c)}`).join('\n');
    entries.push({
      text: `Remove all requests (${n.remove})`,
      danger: true,
      run: () => go('RemoveRequest', `Remove the requests of all ${n.remove} "Not searching" titles (everyone's)? Their Seerr requests and Radarr/Sonarr entries are deleted. Titles with downloaded files are skipped; files are never deleted.\n\n${names}`,
        { risk: 'danger', label: 'Remove all requests' }),
    });
  }
  return entries.length ? moreMenu('Actions for this tab', entries) : null;
}

/** The cards for the chosen scope: normal users see only their own; admins choose all (own first), mine or others. */
export function inScope(s: ItemsResponse, view: { mine: Scope | null }): Card[] {
  if (!s.IsAdmin) view.mine = 'mine';
  else if (view.mine === null) view.mine = 'all';
  if (view.mine === 'all') return [...s.Items].sort((a, b) => Number(b.Mine) - Number(a.Mine));
  return s.Items.filter(c => c.Mine === (view.mine === 'mine'));
}

function emptyText(tab: TabId, mine: Scope | null): string {
  const who = mine === 'mine' ? 'Your requests' : mine === 'all' ? 'Requests' : 'Nothing from others';
  switch (tab) {
    case 'Active': return mine === 'mine' ? 'None of your requests is downloading or being searched right now.'
      : mine === 'all' ? 'Nothing is downloading or being searched right now.' : 'Nothing else is downloading or being searched right now.';
    case 'Requested': return `${who}: nothing waiting for approval or for a decision.`;
    case 'Waiting': return 'Nothing is waiting for its release.';
    default: return 'Nothing finished in the last day.';
  }
}

/**
 * The Jellyfin item a card's poster, title and Jellyfin pill open: a ready film or season itself, else the film or
 * series already in Jellyfin; never a placeholder (those are not sent as LibraryItemId).
 */
export function jellyfinTarget(c: Card): { id: string; what: string } | null {
  if (c.Step === 'Ready' && c.ItemId) return { id: c.ItemId, what: c.Kind === 'movie' ? 'film' : 'season' };
  if (c.LibraryItemId) return { id: c.LibraryItemId, what: c.Kind === 'movie' ? 'film' : 'series' };
  return null;
}

const detailsHref = (id: string): string => `#/details?id=${encodeURIComponent(id)}`;

function cover(c: Card, target: { id: string; what: string } | null): HTMLElement {
  const id = c.ItemId ?? c.BarItemIds?.[0];
  const src = id ? api.itemImage(id, 180) : c.PosterUrl;
  const fallback = (): HTMLElement => icon(c.Kind === 'movie' ? 'movie' : 'tv');
  // an item without a picture (a placeholder Jellyfin has no image for yet): the TMDB poster, else the icon
  const img = src ? h('img', {
    attrs: { src, alt: '', loading: 'lazy', decoding: 'async' },
    on: { error: e => { const el = e.target as HTMLImageElement; if (c.PosterUrl && el.getAttribute('src') !== c.PosterUrl) el.src = c.PosterUrl; else el.replaceWith(fallback()); } },
  }) : fallback();
  return target
    ? h('a', { class: 'jdp-cover jdp-cover-link', attrs: { href: detailsHref(target.id), title: `Open in Jellyfin (${target.what})`, 'aria-label': `Open ${f.title(c)} in Jellyfin` } }, img)
    : h('div', { class: 'jdp-cover' }, img);
}

function card(c: Card, isAdmin: boolean, view: View, redraw: () => void): HTMLElement {
  const t = f.tone(c);
  const problem = f.attentionLabel(c.Attention);
  const target = jellyfinTarget(c);
  const li = h('li', { class: `jdp-card jdp-tone-${t}`, attrs: { 'data-key': c.Key, 'data-sig': cardSig(c, view) } });

  const note = f.cardNote(c);
  const titleEl = h('h2', { class: 'jdp-card-title' }, target
    ? h('a', { class: 'jdp-card-title-link', text: f.title(c), attrs: { href: detailsHref(target.id) } })
    : f.title(c));
  const size = c.Tab === 'Active' ? f.sizeLine(c) : null;
  const nextEp = c.Kind === 'season' && c.Tab !== 'Waiting' ? f.nextEpisode(c.Episodes) : null;
  const titleLine = h('div', { class: 'jdp-title-line' }, titleEl,
    size ? h('span', { class: 'jdp-title-bit jdp-size', text: size }) : null,
    nextEp ? h('span', { class: 'jdp-title-bit jdp-next', text: nextEp }) : null);
  const head = h('div', { class: 'jdp-card-head' }, h('div', { class: 'jdp-head-main' }, titleLine, chain(c)),
    h('div', { class: 'jdp-head-end' }, quickIcons(c, target, isAdmin, view), note ? h('span', { class: 'jdp-card-note', text: note }) : null));
  const body = h('div', { class: 'jdp-card-body' }, head);

  const moving = !['PendingApproval', 'Approved', 'Searching', 'WaitingForRelease', 'Ready'].includes(c.Step) && !f.notSearched(c);
  if ((c.Tab === 'Active' && moving) || (c.Step === 'Ready' && c.Kind === 'season')) body.append(bar(c.Step === 'Ready' ? 1 : c.Progress, t));

  const season = f.seasonLines(c.Summary);
  const bits = [season?.count, season?.states, c.SlowUpdates && c.Tab === 'Active' ? 'updates about every minute' : null,
    c.Step === 'Unpacking' && c.EtaSeconds == null ? 'no estimate yet' : null].filter(Boolean) as string[];
  if (bits.length) body.append(h('p', { class: 'jdp-card-line' }, ...bits.map(b => h('span', { class: 'jdp-bit', text: b }))));

  if (problem && isAdmin && c.AttentionDetail) body.append(h('p', { class: 'jdp-detail', text: c.AttentionDetail }));
  // what happens right now in the last two steps, for everyone
  if (c.Step === 'Importing' && !c.Attention) body.append(h('p', { class: 'jdp-detail jdp-scan', text: `${f.arrName(c)} is moving the file into the library folder.` }));
  if (c.Step === 'WaitingForJellyfin') body.append(scanLine(c));

  if (c.NoAccess) body.append(h('p', { class: 'jdp-detail jdp-noaccess', text: f.noAccessNote(c) }));
  if (c.Kind === 'season' && c.Episodes?.length) body.append(episodes(c, view, redraw));

  const footer = h('div', { class: 'jdp-card-actions' });
  if (c.Step === 'Ready' && c.ItemId) {
    footer.append(h('a', { class: 'emby-button raised button-submit jdp-play', attrs: { href: detailsHref(c.ItemId) } }, icon('play_arrow'), ' Play'));
  }
  if (isAdmin) for (const b of adminButtons(c, view, redraw)) footer.append(b);
  if (footer.childElementCount) body.append(footer);
  const result = view.notes.get(c.Key);
  if (result) body.append(h('p', { class: `jdp-result ${result.ok ? 'jdp-ok' : 'jdp-fail'}`, text: result.text, attrs: { role: 'status' } }));

  li.append(cover(c, target), body);
  return li;
}

/** "Adding to Jellyfin": the scan state for admins, a plain line for everyone else. */
function scanLine(c: Card): HTMLElement {
  const text = f.scanLine(c.Scan) ?? 'Waiting for Jellyfin to add it.';
  const run = !!c.Scan?.Running;
  return h('p', { class: `jdp-detail jdp-scan jdp-scan-live${run ? ' jdp-scanning' : ''}` }, icon(run ? 'sync' : 'schedule', 'jdp-scan-icon'), h('span', { class: 'jdp-scan-text', text }));
}

function chain(c: Card): HTMLElement {
  const at = f.chainIndex(c);
  const ol = h('ol', { class: 'jdp-chain', attrs: { 'aria-label': `Step: ${f.pillText(c)}` } });
  const kind = f.pillKind(c);
  f.CHAIN.forEach((name, i) => {
    const now = i === at;
    const state = i < at ? 'done' : now ? 'now' : 'todo';
    if (i > 0) ol.append(h('li', { class: 'jdp-chain-sep', text: '›', attrs: { 'aria-hidden': 'true', role: 'presentation' } }));
    ol.append(h('li', {
      class: `jdp-chain-${state}${now ? ` jdp-chain-pill jdp-pill-${kind}` : ''}`,
      text: now ? f.pillText(c) : name,
      attrs: { title: f.CHAIN_HELP[name], ...(now ? { 'aria-current': 'step' } : {}) },
    }));
  });
  return ol;
}

/** Moves an existing bar instead of drawing a new one. */
export function setBar(barEl: Element | null, progress: number): void {
  const fg = barEl?.querySelector<HTMLElement>('.itemProgressBarForeground');
  if (!barEl || !fg) return;
  const pct = Math.max(0, Math.min(100, progress * 100));
  fg.style.width = `${pct.toFixed(1)}%`;
  barEl.setAttribute('aria-valuenow', pct.toFixed(0));
}

export function bar(progress: number, t: string): HTMLElement {
  const pct = Math.max(0, Math.min(100, progress * 100));
  return h('div', {
    class: `itemProgressBar jdp-bar jdp-bar-${t}`,
    attrs: { role: 'progressbar', 'aria-valuemin': '0', 'aria-valuemax': '100', 'aria-valuenow': pct.toFixed(0) },
  }, h('div', { class: 'itemProgressBarForeground', attrs: { style: `width:${pct.toFixed(1)}%` } }));
}

function episodes(c: Card, view: View, redraw: () => void): HTMLElement {
  const open = view.open.has(c.Key);
  const wrap = h('div', { class: 'jdp-episodes' });
  wrap.append(h('button', {
    class: 'emby-button button-flat jdp-link',
    text: open ? 'Hide episodes' : `Show ${c.Episodes!.length} episodes`,
    attrs: { type: 'button', 'aria-expanded': String(open) },
    on: { click: () => { if (open) view.open.delete(c.Key); else view.open.add(c.Key); redraw(); } },
  }));
  if (open) {
    const ul = h('ul', { class: 'jdp-episode-list' });
    for (const e of c.Episodes!) {
      ul.append(h('li', { attrs: { 'data-ep': String(e.Number) } }, h('span', { class: 'jdp-ep-no', text: `E${String(e.Number).padStart(2, '0')}` }),
        h('span', { class: 'jdp-ep-title', text: e.Title ?? '' }), h('span', { class: 'jdp-ep-state', text: f.episodeState(e) })));
    }
    wrap.append(ul);
  }
  return wrap;
}

// ---------------------------------------------------------------- quick-open pills

const QUEUE_STEPS = ['Downloading', 'Paused', 'Verifying', 'Repairing', 'Unpacking', 'Importing'];

function logo(name: string): string {
  try {
    return api.url(`DownloadProgress/Web/logo-${name}.svg`);
  } catch {
    return 'icon:open_in_new';
  }
}

/** Jellyfin's own icon, as the web client links it (same origin). */
function jellyfinIcon(): string {
  const link = document.querySelector<HTMLLinkElement>('link[rel="apple-touch-icon"], link[rel~="icon"]');
  if (!link?.href) return 'icon:play_circle';
  const u = new URL(link.href, location.href);
  return u.origin === location.origin ? u.pathname : 'icon:play_circle';
}

function quickIcons(c: Card, target: { id: string } | null, isAdmin: boolean, view: View): HTMLElement | null {
  const box = h('div', { class: 'jdp-quick' });
  // waiting titles with a date open the calendar page Jellyfin Enhanced adds (when it is on); an estimate is not in it
  if (view.calendar && c.Tab === 'Waiting' && f.date(c.ExpectedRelease) && c.ExpectedReleaseKind !== 'Estimated') {
    const href = view.calendar;
    box.append(quick('calendar', 'icon:calendar_month', [{ text: `Show in calendar (${f.releasePhrase(c) ?? f.date(c.ExpectedRelease)})`, label: 'Calendar', go: () => { location.hash = href; } }]));
  }
  if (target) box.append(quick('jf', jellyfinIcon(), [{ text: 'Open in Jellyfin', label: 'Jellyfin', go: () => { location.hash = detailsHref(target.id); } }]));
  if (isAdmin) {
    const app = f.arrName(c);
    const links: { text: string; label: string; url: string }[] = [];
    if (c.ArrUrl && externalUrl(c.ArrUrl)) links.push({ text: `Open in ${app}`, label: app, url: c.ArrUrl });
    if (c.ArrQueueUrl && externalUrl(c.ArrQueueUrl) && c.Tab === 'Active' && QUEUE_STEPS.includes(c.Step)) links.push({ text: `Open in ${app} queue`, label: 'Queue', url: c.ArrQueueUrl });
    const [l0, ...more] = links.map(l => ({ text: l.text, label: l.label, go: () => openExternal(l.url) }));
    if (l0) box.append(quick(app.toLowerCase(), logo(app.toLowerCase()), [l0, ...more]));
    if (c.ClientName && c.ClientUrl && externalUrl(c.ClientUrl) && c.Tab === 'Active' && QUEUE_STEPS.includes(c.Step)) {
      const url = c.ClientUrl;
      box.append(quick('client', logo(c.ClientName.toLowerCase()), [{ text: `Open in ${c.ClientName}`, label: c.ClientName, go: () => openExternal(url) }]));
    }
  }
  return box.childElementCount ? box : null;
}

// ---------------------------------------------------------------- admin actions

interface Act { action: string; label: string; ask: string; days?: number; danger?: boolean; primary?: boolean }

function removeRequest(name: string, arr: string | null): Act {
  return {
    action: 'RemoveRequest', label: 'Remove request', danger: true,
    ask: `Remove the request for ${name}? The Seerr request${arr ? ` and the ${arr} entry are` : ' is'} deleted. Only works when nothing is downloaded for it yet. Files are never deleted.`,
  };
}

/** Admin actions for a card, in the order they show. */
export function actionsFor(c: Card): Act[] {
  const name = f.title(c);
  const arr = f.arrName(c);
  if (c.Step === 'PendingApproval') {
    return [
      { action: 'Approve', label: 'Approve', ask: `Approve the request for ${name}?` },
      { action: 'Decline', label: 'Decline', ask: `Decline the request for ${name}?`, danger: true },
    ];
  }
  const out: Act[] = [];
  if (c.Step === 'WaitingForJellyfin') out.push({ action: 'ScanNow', label: 'Scan now', ask: `Scan the folder of ${name} in Jellyfin now?` });
  if (f.notSearched(c)) {
    // the plugin never changes monitoring: "not monitored" only has its label and the Radarr/Sonarr pill
    if (c.Attention === 'NotMonitored') return out;
    if (c.Attention === 'NotInArr') out.push({ action: 'AddToArr', label: `Add to ${arr}`, ask: `Add ${name} to ${arr}? Seerr gets the request again (same requester${c.Kind === 'season' ? ", with the other seasons of this show that are only in Seerr" : ""}) and sends it to ${arr}.` });
    else out.push({ action: 'SearchMissing', label: 'Search', ask: `Ask ${arr} to search for ${c.Kind === 'movie' ? 'the film' : `season ${c.Season}`} now? Monitoring is not changed.` });
    if (c.ArrOnly) out.push(removeFromArr(name, arr));
    else out.push(removeRequest(name, c.Attention === 'NotInArr' ? null : arr));
    return out;
  }
  if (f.notFound(c)) {
    out.push({ action: 'SearchAgain', label: 'Search again', ask: `Search for ${name} again?` });
    for (const [days, label] of [[90, '3 months'], [180, '6 months'], [365, '1 year']] as const) {
      out.push({ action: 'MarkWaiting', days, label: `Keep waiting ${label}`, ask: `Keep waiting for ${name}? It moves to Waiting and is searched again in ${label}. If a release turns up earlier, it comes back by itself.` });
    }
    out.push(c.ArrOnly ? removeFromArr(name, arr) : removeRequest(name, arr));
    return out;
  }
  const hasDownload = (c.Downloads?.length ?? 0) > 0 || (c.Tab === 'Active' && !['WaitingForJellyfin', 'Searching', 'Approved', 'Ready'].includes(c.Step));
  if (hasDownload && c.Step !== 'Ready') {
    if (c.Step === 'Paused') out.push({ action: 'Resume', label: 'Resume', ask: `Resume the download of ${name}?` });
    else if (c.Step === 'Downloading' && !c.Attention) out.push({ action: 'Pause', label: 'Pause', ask: `Pause the download of ${name}?` });
    out.push({ action: 'BlocklistAndSearch', label: 'Blocklist and search', ask: `Blocklist this release of ${name} and search for another one?`, danger: true });
    out.push({ action: 'Remove', label: 'Remove download', ask: `Remove the download of ${name}? Radarr/Sonarr will not search again by itself.`, danger: true });
  }
  const noRelease = ['Searching', 'WaitingForRelease'].includes(c.Step);
  if (noRelease) out.push({ action: 'SearchAgain', label: c.Tab === 'Waiting' ? 'Search now' : 'Search again', ask: `Search for ${name} again?` });
  if (!hasDownload && noRelease && !c.OnHold) {
    if (c.Tab !== 'Waiting') {
      for (const [days, label] of [[20, '20 days'], [30, '1 month'], [90, '3 months']] as const) {
        out.push({ action: 'MarkWaiting', days, label: `Search again in ${label}`, ask: `Move ${name} to Waiting and search again in ${label}?` });
      }
    }
    out.push({ action: 'MarkWaiting', days: 0, label: 'Put on hold', ask: `Put ${name} on hold? It moves to Waiting and is not searched again until you choose "Search now". If a release turns up anyway, it comes back by itself.` });
  }
  return out;
}

function removeFromArr(name: string, arr: string): Act {
  return { action: 'RemoveFromArr', label: `Remove from ${arr}`, danger: true, ask: `Remove ${name} from ${arr}? Only works when nothing is downloaded for it. Files are never deleted.` };
}

/** Something is wrong with the download: retrying with another release comes first, and the risky buttons show. */
export function trouble(c: Card): boolean {
  return c.Attention === 'DownloadFailed' || c.Attention === 'ImportBlocked' || c.Stalled || !!c.NoProgress;
}

const look = (a: Act): string => (a.action === 'BlocklistAndSearch' ? 'warn' : a.danger ? 'danger' : 'plain');

/** The card's buttons: buttons first (red ones last), then a drop-down at the far right. */
function adminButtons(c: Card, view: View, redraw: () => void): HTMLElement[] {
  let acts = actionsFor(c);
  const busyLabel = view.busy.get(c.Key);
  const busy = busyLabel !== undefined;
  const bad = trouble(c);
  if (bad) {
    acts = acts.map(a => (a.action === 'BlocklistAndSearch' ? { ...a, label: 'Retry (blocklist and search)', primary: true } : a));
    acts.sort((a, b) => Number(!!b.primary) - Number(!!a.primary));
  }
  const go = (a: Act): void => { void run(c, a, view, redraw); };
  const button = (a: Act): HTMLElement => {
    const mine = busy && a.label === busyLabel;
    return h('button', {
      class: `emby-button raised jdp-action jdp-act-${look(a)}${a.primary ? ' jdp-act-primary' : ''}${mine ? ' jdp-busy' : ''}`,
      attrs: { type: 'button', ...(busy ? { disabled: 'disabled' } : {}), ...(mine ? { 'aria-busy': 'true' } : {}) },
      on: { click: () => go(a) },
    }, mine ? icon('sync', 'jdp-busy-icon jdp-spin') : null, a.label);
  };
  // the "later" choices go in a labelled drop-down; on a healthy download Blocklist and Remove wait in "…"
  const later = (a: Act): boolean => a.action === 'MarkWaiting' && (a.days ?? 0) > 0;
  const tucked = (a: Act): boolean => (a.action === 'BlocklistAndSearch' || a.action === 'Remove') && !bad;
  const shown = acts.filter(a => !later(a) && !tucked(a));
  const out = shown.map(button);
  // a blocked import: look at the reason in the Radarr/Sonarr queue first, before blocklisting
  if (c.Attention === 'ImportBlocked' && c.ArrQueueUrl && externalUrl(c.ArrQueueUrl)) {
    const app = f.arrName(c);
    const url = c.ArrQueueUrl;
    const src = logo(app.toLowerCase());
    const q = h('button', { class: 'emby-button raised jdp-action jdp-act-plain jdp-act-queue', attrs: { type: 'button' }, on: { click: () => openExternal(url) } },
      src.startsWith('icon:') ? icon('open_in_new') : h('img', { class: 'jdp-act-logo', attrs: { src, alt: '' } }), ` Open ${app} queue`);
    const at = out.findIndex(b => b.classList.contains('jdp-act-warn'));
    out.splice(at < 0 ? 0 : at, 0, q);
  }
  const rest = acts.filter(a => !shown.includes(a));
  const keep = rest.length > 0 && rest.every(a => a.label.startsWith('Keep waiting '));
  const searchIn = rest.length > 0 && rest.every(a => a.label.startsWith('Search again in '));
  const prefix = keep ? 'Keep waiting ' : searchIn ? 'Search again in ' : '';
  const red = out.filter(b => b.classList.contains('jdp-act-danger'));
  const ordered = out.filter(b => !red.includes(b)).concat(red);
  if (rest.length) {
    const menuBusy = busy && !shown.some(a => a.label === busyLabel);
    const menu = moreMenu(prefix ? `${prefix.trim()} … for ${f.title(c)}` : `More actions for ${f.title(c)}`,
      rest.map(a => ({ text: a.label.slice(prefix.length), danger: a.danger, disabled: busy, run: () => go(a) })), prefix ? prefix.trim() : undefined);
    const toggle = menu.querySelector<HTMLButtonElement>(':scope > button');
    if (toggle && busy) {
      toggle.disabled = true;
      if (menuBusy) {
        // the action came from this drop-down: its button shows the spinner
        toggle.classList.add('jdp-busy');
        toggle.setAttribute('aria-busy', 'true');
        toggle.prepend(icon('sync', 'jdp-busy-icon jdp-spin'));
      }
    }
    ordered.push(menu);
  }
  return ordered;
}

async function run(c: Card, a: Act, view: View, redraw: () => void): Promise<void> {
  const name = f.title(c);
  let folder: string | undefined;
  let profile: number | undefined;
  if (a.action === 'Approve' || a.action === 'AddToArr') {
    // more than one root folder in Seerr: choose folder and profile; otherwise the plain confirm
    const t = await api.targets(c.Key).catch(() => null);
    if (t && t.Folders.length > 1) {
      const q = a.action === 'Approve' ? `Approve the request for ${name}? Download it into:` : `${a.label}: ${name}. Download it into:`;
      const chosen = await folderDialog(q, a.label, t.Folders, t.Profiles ?? []);
      if (!chosen) return;
      folder = chosen.folder.Path;
      profile = chosen.profileId;
    } else if (!(await confirmDialog(a.ask))) {
      return;
    }
  } else {
    const risk = a.action === 'BlocklistAndSearch' ? 'warn' : a.danger ? 'danger' : null;
    if (!(await confirmDialog(a.ask, risk ? { risk, label: a.label } : undefined))) return;
  }
  view.busy.set(c.Key, a.label);
  view.notes.delete(c.Key);
  redraw();
  const r = await api.action(c.Key, a.action, a.days, folder, profile).catch(() => ({ Ok: false, Message: 'The server did not answer.' }));
  view.busy.delete(c.Key);
  // no success text: the card shows the new state; errors stay until the next action on the card
  if (!r.Ok) view.notes.set(c.Key, { ok: false, text: r.Message });
  else view.moved.set(c.Key, { tab: c.Tab, until: Date.now() + 15000 });
  redraw();
  store.kick();
}

/** Links to Radarr/Sonarr and the download clients come from the admin's settings: plain http(s) addresses only. */
export function externalUrl(u: string): boolean {
  return /^https?:\/\/[^/\s?#@]+(\/[^\s]*)?$/.test(u);
}

/** Opens an admin link in a new tab, without an opener. */
export function openExternal(url: string): void {
  if (externalUrl(url)) window.open(url, '_blank', 'noopener,noreferrer');
}
