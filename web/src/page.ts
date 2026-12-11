import * as api from './api';
import { clear, h, icon } from './dom';
import * as f from './format';
import * as push from './push';
import * as store from './store';
import type { Card, ItemsResponse } from './types';

const TABS = [
  { id: 'Active', label: 'Active' },
  { id: 'Requested', label: 'Requested' },
  { id: 'NotFound', label: 'Not found' },
  { id: 'Waiting', label: 'Waiting' },
  { id: 'Ready', label: 'Ready' },
] as const;

type TabId = (typeof TABS)[number]['id'];

type Scope = 'all' | 'mine' | 'others';
interface View { alerts?: HTMLElement; tab: TabId; mine: Scope | null; open: Set<string>; busy: Set<string>; notes: Map<string, { ok: boolean; text: string }>; focusKey: string | null }

export const PAGE_URL = '/DownloadProgress/Web/Page';

export function pageHref(cardKey?: string): string {
  return `#/userpluginsettings.html?pageUrl=${PAGE_URL}${cardKey ? `&card=${encodeURIComponent(cardKey)}` : ''}`;
}

/** Mounts the page into its host element; returns an unmount function. */
export function mount(root: HTMLElement): () => void {
  const view: View = { tab: 'Active', mine: null, open: new Set(), busy: new Set(), notes: new Map(), focusKey: null };
  const params = new URLSearchParams(location.hash.split('?')[1] ?? '');
  view.focusKey = params.get('card');
  view.alerts = push.control();
  root.classList.add('jdp-page');
  let last: ItemsResponse | null = null;

  const render = (s: ItemsResponse): void => {
    last = s;
    if (view.focusKey) {
      const target = s.Items.find(c => c.Key === view.focusKey);
      if (target) {
        view.tab = target.Tab;
        if (view.mine !== 'all') view.mine = target.Mine ? 'mine' : 'others';
      }
    }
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
  if (!store.current()) draw(root, null, view, () => undefined);
  return () => {
    unsub();
    unwatch();
  };
}

function byKey(list: Element | null, key: string): HTMLElement | null {
  for (const el of Array.from(list?.children ?? [])) if ((el as HTMLElement).dataset.key === key) return el as HTMLElement;
  return null;
}

/** What a card shows apart from its moving numbers; a change rebuilds the card. */
function cardSig(c: Card, view: View): string {
  const { Progress: _p, LeftBytes: _l, EtaSeconds: eta, Episodes: eps, ...rest } = c;
  return JSON.stringify([rest, eta == null, eps?.map(e => [e.Number, e.State]), view.open.has(c.Key), view.busy.has(c.Key), view.notes.get(c.Key)]);
}

/** Updates only the moving numbers of a card that is already on screen. */
function patchCard(el: HTMLElement, c: Card): void {
  setBar(el.querySelector('.jdp-card-body > .jdp-bar'), c.Step === 'Ready' ? 1 : c.Progress);
  const note = el.querySelector('.jdp-card-note');
  const text = c.Tab === 'Waiting' || c.Tab === 'NotFound' ? null : f.timeNote(c);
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

function draw(root: HTMLElement, s: ItemsResponse | null, view: View, redraw: () => void): void {
  if (s) {
    const mineCount = s.Items.filter(c => c.Mine).length;
    const scoped = inScope(s, view);
    const list = scoped.filter(c => c.Tab === view.tab);
    const frame = JSON.stringify([s.IsAdmin, s.Unavailable, view.tab, view.mine, mineCount, s.Items.length, view.notes.get(BULK)?.text ?? '', bulkCounts(s.Items, view.tab),
      TABS.map(t => scoped.filter(c => c.Tab === t.id).length), list.map(c => c.Key)]);
    if (root.dataset.frame === frame) {
      const ul = root.querySelector<HTMLElement>('.jdp-cards');
      for (const c of list) {
        const el = byKey(ul, c.Key);
        if (!el) continue;
        const sig = cardSig(c, view);
        if (el.dataset.sig === sig) patchCard(el, c);
        else el.replaceWith(card(c, s.IsAdmin, view, redraw));
      }
      return;
    }
    root.dataset.frame = frame;
  }

  clear(root);
  root.append(h('h1', { class: 'jdp-heading', text: 'Downloads' }));
  if (view.alerts) root.append(view.alerts);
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
  if (view.tab === 'Requested') {
    // Requests to approve first, then the ones Radarr/Sonarr is searching for, then the ones it will not search for.
    const pending = list.filter(c => c.Step === 'PendingApproval');
    const idle = list.filter(c => c.Step !== 'PendingApproval' && f.notSearched(c));
    const searching = list.filter(c => c.Step !== 'PendingApproval' && !f.notSearched(c));
    for (const [label, group] of [['Needs approval', pending], ['Searching', searching], ['Not searching', idle]] as const) {
      if (group.length === 0) continue;
      ul.append(h('li', { class: 'jdp-group', attrs: { role: 'presentation' } }, h('h3', { class: 'jdp-group-title', text: `${label} (${group.length})` })));
      for (const c of group) ul.append(card(c, s.IsAdmin, view, redraw));
    }
  } else {
    for (const c of list) ul.append(card(c, s.IsAdmin, view, redraw));
  }
  root.append(ul);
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
    search: tab === 'Requested' || tab === 'Waiting' || tab === 'NotFound' ? items.filter(c => c.Tab === tab && ['Searching', 'WaitingForRelease'].includes(c.Step) && !f.notSearched(c)).length : 0,
    approve: tab === 'Requested' ? items.filter(c => c.Step === 'PendingApproval').length : 0,
  };
}

/** "Not searching" cards whose Seerr requests "Remove all requests" deletes (the server picks the same ones). */
export function removable(items: Card[]): Card[] {
  return items.filter(c => c.Tab === 'Requested' && c.Step !== 'PendingApproval' && f.notSearched(c) && !c.ArrOnly);
}

function bulkMenu(s: ItemsResponse, view: View, redraw: () => void): HTMLElement | null {
  const n = bulkCounts(s.Items, view.tab);
  const go = (act: 'SearchAgain' | 'Approve' | 'RemoveRequest', ask: string): void => {
    void confirmDialog(ask).then(async yes => {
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
  const items: { text: string; run: () => void }[] = [];
  if (n.search > 0) items.push({ text: `Search again for all (${n.search})`, run: () => go('SearchAgain', `Ask Radarr/Sonarr to search again for all ${n.search} titles on this tab (everyone's)?`) });
  if (n.approve > 0) items.push({ text: `Approve all (${n.approve})`, run: () => go('Approve', `Approve all ${n.approve} pending requests (everyone's)?`) });
  if (n.remove > 0) {
    const names = removable(s.Items).map(c => `• ${f.title(c)}`).join('\n');
    items.push({
      text: `Remove all requests (${n.remove})`,
      run: () => go('RemoveRequest', `Delete the Seerr requests of all ${n.remove} "Not searching" titles (everyone's), and their media data in Seerr? Files, Radarr, Sonarr and Jellyfin are not touched.\n\n${names}`),
    });
  }
  return items.length ? moreMenu('Actions for this tab', items) : null;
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
    case 'Active': return mine === 'mine' ? 'None of your requests is downloading right now.' : mine === 'all' ? 'Nothing is downloading right now.' : 'Nothing else is downloading right now.';
    case 'Requested': return `${who}: nothing waiting for approval or a release search.`;
    case 'NotFound': return 'No title has gone without a release for long.';
    case 'Waiting': return 'Nothing is waiting for its release.';
    default: return 'Nothing finished in the last day.';
  }
}

function cover(c: Card): HTMLElement {
  const id = c.ItemId ?? c.BarItemIds?.[0];
  const src = id ? api.itemImage(id, 180) : c.PosterUrl;
  return h('div', { class: 'jdp-cover' }, src ? h('img', { attrs: { src, alt: '', loading: 'lazy', decoding: 'async' } }) : icon(c.Kind === 'movie' ? 'movie' : 'tv'));
}

function card(c: Card, isAdmin: boolean, view: View, redraw: () => void): HTMLElement {
  const t = f.tone(c);
  const problem = f.attentionLabel(c.Attention);
  const li = h('li', { class: `jdp-card jdp-tone-${t}`, attrs: { 'data-key': c.Key, 'data-sig': cardSig(c, view) } });

  const note = c.Tab === 'NotFound' ? f.searchingFor(c.SearchingSince) : c.Tab === 'Waiting' ? (c.OnHold ? 'on hold, not searching' : f.date(c.ExpectedRelease) ? `expected ${f.date(c.ExpectedRelease)}` : f.date(c.RetryAt) ? `next try ${f.date(c.RetryAt)}` : null)
    : f.timeNote(c);
  const head = h('div', { class: 'jdp-card-head' },
    h('h2', { class: 'jdp-card-title', text: f.title(c) }),
    note ? h('span', { class: 'jdp-card-note', text: note }) : null);

  const body = h('div', { class: 'jdp-card-body' }, head, chain(c));

  if (c.Tab === 'Active' || (c.Step === 'Ready' && c.Kind === 'season')) {
    body.append(bar(c.Step === 'Ready' ? 1 : c.Progress, t));
  }

  const line = h('p', { class: 'jdp-card-line' },
    h('span', { class: `jdp-step jdp-step-${t}`, text: problem ?? f.stepLabel(c.Step) }));
  const bits: string[] = [];
  const season = f.seasonLines(c.Summary);
  if (season) bits.push(season.count, season.states);
  const size = c.Tab === 'Active' ? f.sizeLine(c) : null;
  if (size) bits.push(size);
  if (c.SlowUpdates && c.Tab === 'Active') bits.push('updates about every minute');
  if (c.Kind === 'season' && c.Tab !== 'Waiting') {
    const next = f.nextEpisode(c.Episodes);
    if (next) bits.push(next);
  }
  if (c.Step === 'Unpacking' && c.EtaSeconds == null) bits.push('no estimate yet');
  for (const b of bits.filter(Boolean)) line.append(h('span', { class: b === size ? 'jdp-bit jdp-size' : 'jdp-bit', text: b }));
  body.append(line);

  if (problem && isAdmin && c.AttentionDetail) body.append(h('p', { class: 'jdp-detail', text: c.AttentionDetail }));
  const scan = isAdmin ? f.scanLine(c.Scan) : null;
  if (scan) body.append(h('p', { class: 'jdp-detail jdp-scan', text: scan }));
  if (isAdmin) {
    const who = c.Requesters?.length ? `Requested by ${c.Requesters.join(', ')}` : c.ArrOnly ? 'Added in Radarr/Sonarr, no request' : null;
    const dl = c.Downloads?.[0];
    const meta = [who, dl ? [dl.Release, dl.Client, dl.Indexer].filter(Boolean).join(' · ') : null].filter(Boolean) as string[];
    if (meta.length) body.append(h('p', { class: 'jdp-meta', text: meta.join(' — ') }));
  }

  if (c.Kind === 'season' && c.Episodes?.length) body.append(episodes(c, view, redraw));

  const footer = h('div', { class: 'jdp-card-actions' });
  if (c.Step === 'Ready' && c.ItemId) {
    footer.append(h('a', { class: 'emby-button raised button-submit jdp-play', attrs: { href: `#/details?id=${c.ItemId}` } }, icon('play_arrow'), ' Play'));
  }
  if (c.LibraryItemId && f.notSearched(c)) {
    footer.append(h('a', { class: 'emby-button button-flat jdp-open-item', attrs: { href: `#/details?id=${encodeURIComponent(c.LibraryItemId)}` } }, icon('open_in_new'), ' Open in Jellyfin'));
  }
  if (isAdmin) for (const b of adminButtons(c, view, redraw)) footer.append(b);
  if (footer.childElementCount) body.append(footer);
  const result = view.notes.get(c.Key);
  if (result) body.append(h('p', { class: `jdp-result ${result.ok ? 'jdp-ok' : 'jdp-fail'}`, text: result.text, attrs: { role: 'status' } }));

  li.append(cover(c), body);
  return li;
}

function chain(c: Card): HTMLElement {
  const at = f.chainIndex(c.Step);
  const ol = h('ol', { class: 'jdp-chain', attrs: { 'aria-label': `Step: ${f.stepLabel(c.Step)}` } });
  f.CHAIN.forEach((name, i) => {
    const state = i < at || c.Step === 'Ready' ? 'done' : i === at ? 'now' : 'todo';
    ol.append(h('li', { class: `jdp-chain-${state}`, text: name, attrs: i === at ? { 'aria-current': 'step' } : {} }));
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
      const label = f.episodeState(e);
      ul.append(h('li', { attrs: { 'data-ep': String(e.Number) } }, h('span', { class: 'jdp-ep-no', text: `E${String(e.Number).padStart(2, '0')}` }),
        h('span', { class: 'jdp-ep-title', text: e.Title ?? '' }), h('span', { class: 'jdp-ep-state', text: label })));
    }
    wrap.append(ul);
  }
  return wrap;
}

interface Act { action: string; label: string; ask: string; days?: number; danger?: boolean }

/** Admin actions for a card; the first is the main button, the rest go under "…" (except approve/decline). */
export function actionsFor(c: Card): Act[] {
  const name = f.title(c);
  if (c.Step === 'PendingApproval') {
    return [
      { action: 'Approve', label: 'Approve', ask: `Approve the request for ${name}?` },
      { action: 'Decline', label: 'Decline', ask: `Decline the request for ${name}?`, danger: true },
    ];
  }
  const out: Act[] = [];
  // Imported but not in Jellyfin: the main button; for a season still downloading other episodes, under "…".
  const scanNow: Act = { action: 'ScanNow', label: 'Scan now', ask: `Scan the folder of ${name} in Jellyfin now?` };
  if (c.Step === 'WaitingForJellyfin') out.push(scanNow);
  if (f.notSearched(c)) {
    // A search here would find nothing: the fix is in Radarr/Sonarr, or the request goes.
    if (!c.ArrOnly) out.push({ action: 'RemoveRequest', label: 'Remove request', danger: true, ask: `Remove the request for ${name}? Its Seerr request and Seerr's data for the title are deleted, so the card goes away. Files, Radarr/Sonarr and Jellyfin are not changed.` });
    return out;
  }
  if (c.Tab === 'NotFound') {
    // Searched for a long time without a release: try once more, wait months, or give up on it.
    out.push({ action: 'SearchAgain', label: 'Search again', ask: `Search for ${name} again?` });
    for (const [days, label] of [[90, '3 months'], [180, '6 months'], [365, '1 year']] as const) {
      out.push({ action: 'MarkWaiting', days, label: `Keep waiting ${label}`, ask: `Keep waiting for ${name}? It moves to Waiting and is searched again in ${label}. If a release turns up earlier, it comes back by itself.` });
    }
    const arr = c.Kind === 'movie' ? 'Radarr' : 'Sonarr';
    const what = c.Kind === 'movie' ? 'the film' : `season ${c.Season}`;
    out.push(c.ArrOnly
      ? { action: 'RemoveRequest', label: 'Stop searching', danger: true, ask: `Stop searching for ${name}? ${arr} stops monitoring ${what}. No files are deleted.` }
      : { action: 'RemoveRequest', label: 'Remove request', danger: true, ask: `Remove the request for ${name}? Its Seerr request is deleted and ${arr} stops monitoring ${what}, so nothing searches for it any more. No files are deleted.` });
    return out;
  }
  const hasDownload = (c.Downloads?.length ?? 0) > 0 || (c.Tab === 'Active' && c.Step !== 'WaitingForJellyfin');
  if (hasDownload && c.Step !== 'Ready') {
    if (c.Step === 'Paused') out.push({ action: 'Resume', label: 'Resume', ask: `Resume the download of ${name}?` });
    else if (['Grabbed', 'Downloading'].includes(c.Step) && !c.Attention) out.push({ action: 'Pause', label: 'Pause', ask: `Pause the download of ${name}?` });
    out.push({ action: 'BlocklistAndSearch', label: 'Blocklist and search', ask: `Blocklist this release of ${name} and search for another one?`, danger: true });
    out.push({ action: 'Remove', label: 'Remove download', ask: `Remove the download of ${name}? Radarr/Sonarr will not search again by itself.`, danger: true });
  }
  if (['Searching', 'WaitingForRelease'].includes(c.Step) || c.Attention === 'NoReleaseFound') {
    out.push({ action: 'SearchAgain', label: c.Tab === 'Waiting' ? 'Search now' : 'Search again', ask: `Search for ${name} again?` });
  }
  // Waiting and on hold only make sense for a title nothing was found for (not for imports or finished ones).
  const noRelease = ['Searching', 'WaitingForRelease'].includes(c.Step) || c.Attention === 'NoReleaseFound';
  if (!hasDownload && noRelease && !c.OnHold) {
    if (c.Tab !== 'Waiting') {
      for (const [days, label] of [[20, '20 days'], [30, '1 month'], [90, '3 months']] as const) {
        out.push({ action: 'MarkWaiting', days, label: `Search again in ${label}`, ask: `Move ${name} to Waiting and search again in ${label}?` });
      }
    }
    out.push({ action: 'MarkWaiting', days: 0, label: 'Put on hold', ask: `Put ${name} on hold? It moves to Waiting and is not searched again until you choose "Search now". If a release turns up anyway, it comes back by itself.` });
  }
  if (c.Scan && c.Step !== 'WaitingForJellyfin') out.push(scanNow);
  return out;
}

async function run(key: string, a: Act, view: View, redraw: () => void): Promise<void> {
  if (!(await confirmDialog(a.ask))) return;
  view.busy.add(key);
  view.notes.set(key, { ok: true, text: 'Working…' });
  redraw();
  const r = await api.action(key, a.action, a.days).catch(() => ({ Ok: false, Message: 'The server did not answer.' }));
  view.busy.delete(key);
  view.notes.set(key, { ok: r.Ok, text: r.Ok ? `Done: ${r.Message}` : `Failed: ${r.Message}` });
  window.setTimeout(() => { view.notes.delete(key); redraw(); }, 8000);
  redraw();
  store.kick();
}

/** A "…" button with a small menu of text buttons. */
export function moreMenu(label: string, items: { text: string; danger?: boolean; disabled?: boolean; run: () => void }[]): HTMLElement {
  const wrap = h('div', { class: 'jdp-more' });
  // 'dialog' borrows the theme's surface colour for the popup
  const menu = h('div', { class: 'jdp-more-menu dialog', attrs: { role: 'menu', hidden: '' } });
  const toggle = h('button', { class: 'emby-button button-flat jdp-more-toggle', attrs: { type: 'button', 'aria-label': label, 'aria-haspopup': 'menu', 'aria-expanded': 'false' } }, icon('more_horiz'));
  const close = (): void => {
    menu.hidden = true;
    toggle.setAttribute('aria-expanded', 'false');
    document.removeEventListener('click', outside, true);
  };
  const outside = (e: Event): void => { if (!wrap.contains(e.target as Node)) close(); };
  for (const it of items) {
    menu.append(h('button', {
      class: `emby-button button-flat jdp-more-item${it.danger ? ' jdp-danger' : ''}`,
      text: it.text,
      attrs: { type: 'button', role: 'menuitem', ...(it.disabled ? { disabled: 'disabled' } : {}) },
      on: { click: () => { close(); it.run(); } },
    }));
  }
  toggle.addEventListener('click', () => {
    if (!menu.hidden) { close(); return; }
    menu.hidden = false;
    toggle.setAttribute('aria-expanded', 'true');
    document.addEventListener('click', outside, true);
  });
  menu.addEventListener('keydown', e => { if (e.key === 'Escape') { close(); toggle.focus(); } });
  wrap.append(toggle, menu);
  return wrap;
}

function adminButtons(c: Card, view: View, redraw: () => void): HTMLElement[] {
  const acts = actionsFor(c);
  const busy = view.busy.has(c.Key);
  const button = (a: Act): HTMLElement => h('button', {
    class: `emby-button ${a.danger ? 'button-flat jdp-danger' : 'raised'} jdp-action`,
    text: a.label,
    attrs: { type: 'button', ...(busy ? { disabled: 'disabled' } : {}) },
    on: { click: () => { void run(c.Key, a, view, redraw); } },
  });
  const direct = c.Step === 'PendingApproval' ? acts : acts.slice(0, 1);
  const rest = acts.slice(direct.length);
  const out = direct.map(button);
  const items = rest.map(a => ({ text: a.label, danger: a.danger, disabled: busy, run: () => { void run(c.Key, a, view, redraw); } }));
  for (const l of arrLinks(c)) items.push({ text: l.text, danger: false, disabled: false, run: () => openExternal(l.url) });
  if (items.length) out.push(moreMenu(`More actions for ${f.title(c)}`, items));
  return out;
}

/** "Open in Radarr/Sonarr" entries: the title's page there and, while it downloads, the queue. */
export function arrLinks(c: Card): { text: string; url: string }[] {
  const app = c.Kind === 'movie' ? 'Radarr' : 'Sonarr';
  const out: { text: string; url: string }[] = [];
  if (c.ArrUrl && externalUrl(c.ArrUrl)) out.push({ text: `Open in ${app}`, url: c.ArrUrl });
  if (c.ArrQueueUrl && externalUrl(c.ArrQueueUrl)) out.push({ text: `Open ${app} queue`, url: c.ArrQueueUrl });
  return out;
}

/** Links to Radarr/Sonarr come from the admin's settings: plain http(s) addresses only, opened without an opener. */
export function externalUrl(u: string): boolean {
  return /^https?:\/\/[^/\s?#@]+(\/[^\s]*)?$/.test(u);
}

function openExternal(url: string): void {
  if (externalUrl(url)) window.open(url, '_blank', 'noopener,noreferrer');
}

/** A small themed confirm dialog (native <dialog>, text only). */
export function confirmDialog(question: string): Promise<boolean> {
  return new Promise(resolve => {
    const yes = h('button', { class: 'emby-button raised button-submit', text: 'Yes', attrs: { type: 'button' } });
    const no = h('button', { class: 'emby-button raised button-cancel', text: 'Cancel', attrs: { type: 'button' } });
    const dlg = h('dialog', { class: 'jdp-dialog dialog', attrs: { 'aria-label': 'Confirm' } },
      h('p', { class: 'jdp-dialog-text', text: question }), h('div', { class: 'jdp-dialog-buttons' }, no, yes));
    const done = (v: boolean): void => {
      dlg.close();
      dlg.remove();
      resolve(v);
    };
    yes.addEventListener('click', () => done(true));
    no.addEventListener('click', () => done(false));
    dlg.addEventListener('cancel', e => { e.preventDefault(); done(false); });
    document.body.append(dlg);
    if (typeof dlg.showModal === 'function') dlg.showModal();
    else dlg.setAttribute('open', '');
    no.focus();
  });
}
