// The "On its way" row on the home screen: own titles first, then the others.
import * as api from './api';
import { clear, h, icon } from './dom';
import * as f from './format';
import { pageHref } from './page';
import { bar, setBar } from './page';
import * as store from './store';
import type { Card } from './types';

const ROW = 'jdp-home-row';

/** The cards the row shows: not those given up on (Not found), and "Not searching" ones only when the setting asks. */
export function rowCards(s: { Items: Card[]; RowShowsNotSearched?: boolean; RowHidden?: string[] }): Card[] {
  // a saved "Grabbed" (before 0.4) hides "Downloading", which now holds it
  const hidden = new Set((s.RowHidden ?? []).map(x => (x === 'Grabbed' ? 'Downloading' : x)));
  return s.Items.filter(c => !f.notFound(c) && (s.RowShowsNotSearched === true || !f.notSearched(c)) && !hidden.has(rowState(c)));
}

/** The row's states, left to right (the settings page lists the same names to hide; server: RowStates.All). */
export const ROW_STATES = ['Importing', 'Unpacking', 'Downloading', 'Approved', 'Requested', 'Ready', 'Waiting'] as const;
export type RowState = typeof ROW_STATES[number];

/**
 * The row state of a card. "Importing" also holds "Adding to Jellyfin", "Imported, not in Jellyfin yet" and every
 * card with an error; "Not searching" cards stay with their step (Approved), as they are no download error.
 */
export function rowState(c: Card): RowState {
  if (c.Tab === 'Ready' || c.Step === 'Ready') return 'Ready';
  if (c.Tab === 'Waiting' || c.Step === 'WaitingForRelease') return 'Waiting';
  if (c.Step === 'PendingApproval') return 'Requested';
  if (f.notSearched(c)) return 'Approved';
  if (c.Step === 'Importing' || c.Step === 'WaitingForJellyfin' || f.tone(c) === 'problem') return 'Importing';
  if (['Verifying', 'Repairing', 'Unpacking'].includes(c.Step)) return 'Unpacking';
  if (['Downloading', 'Paused'].includes(c.Step)) return 'Downloading';
  return 'Approved';
}

export function group(c: Card): number {
  return ROW_STATES.indexOf(rowState(c));
}

/** Left to right by row state; waiting titles by release date, soonest first, undated last; own titles first. */
export function order(cards: Card[]): Card[] {
  const release = (c: Card): number => {
    const t = c.ExpectedRelease ? Date.parse(c.ExpectedRelease) : NaN;
    return Number.isNaN(t) ? Number.POSITIVE_INFINITY : t;
  };
  const waiting = ROW_STATES.indexOf('Waiting');
  return cards
    .map((c, i) => ({ c, i, g: group(c) }))
    .sort((a, b) => a.g - b.g
      || (a.g === waiting ? release(a.c) - release(b.c) : 0)
      || Number(b.c.Mine) - Number(a.c.Mine)
      || a.i - b.i)
    .map(x => x.c);
}

function homeSections(): HTMLElement | null {
  return document.querySelector<HTMLElement>('.homePage:not(.hide) .sections');
}

function rowBar(c: Card): HTMLElement {
  const t = f.tone(c);
  return h('div', { class: `jdp-poster jdp-poster-bare jdp-tone-${t}` }, bar(c.Step === 'Ready' ? 1 : c.Progress, t));
}

/**
 * Where a poster leads. A ready title opens itself in Jellyfin, for everyone. Otherwise own titles (and every
 * title for admins) open the Downloads page at the card; a normal user's page lists only their own requests,
 * so someone else's title opens its Jellyfin item, or nothing.
 */
export function rowHref(c: Card, isAdmin: boolean): string | null {
  if (c.Step === 'Ready' && c.ItemId) return `#/details?id=${encodeURIComponent(c.ItemId)}`;
  if (c.Mine || isAdmin) return pageHref(c.Key);
  const id = c.ItemId ?? c.BarItemIds?.[0];
  return id ? `#/details?id=${encodeURIComponent(id)}` : null;
}

function posterCard(c: Card, isAdmin: boolean): HTMLElement {
  const id = c.ItemId ?? c.BarItemIds?.[0];
  const href = rowHref(c, isAdmin);
  const src = id ? api.itemImage(id, 360) : c.PosterUrl;
  const img = src ? h('img', { class: 'jdp-row-img', attrs: { src, alt: '', loading: 'lazy', decoding: 'async' } }) : icon(c.Kind === 'movie' ? 'movie' : 'tv', 'jdp-row-icon');
  return h('div', { class: 'card overflowPortraitCard card-hoverable jdp-row-card', attrs: { 'data-key': c.Key } },
    h('div', { class: 'cardBox cardBox-bottompadded' },
      h('div', { class: 'cardScalable' },
        h('div', { class: 'cardPadder cardPadder-overflowPortrait' }),
        href
          ? h('a', { class: 'cardImageContainer coveredImage cardContent jdp-row-link', attrs: { href, 'aria-label': `${f.title(c)}: ${f.posterLabel(c)}` } }, img)
          : h('div', { class: 'cardImageContainer coveredImage cardContent jdp-row-link', attrs: { role: 'img', 'aria-label': `${f.title(c)}: ${f.posterLabel(c)}` } }, img),
        rowBar(c)),
      h('div', { class: 'cardText cardTextCentered cardText-first', text: c.Kind === 'season' && c.Season != null ? `${c.Title} S${c.Season}` : c.Title }),
      h('div', { class: `cardText cardTextCentered cardText-secondary jdp-row-step jdp-tone-${f.tone(c)}` }, h('span', { text: f.posterLabel(c) }))));
}

function draw(): void {
  const host = homeSections();
  const s = store.current();
  let row = document.querySelector<HTMLElement>(`.${ROW}`);
  const shown = s ? rowCards(s) : [];
  if (!host || !s || shown.length === 0) {
    row?.remove();
    return;
  }

  if (!row || !host.contains(row)) {
    row?.remove();
    row = h('div', { class: `verticalSection ${ROW}` });
    const first = host.querySelector(':scope > .section0');
    if (first) first.after(row);
    else host.prepend(row);
  }

  const cards = order(shown);
  // Rebuild only when the set of cards or a step changes; progress just moves the bars,
  // so the row keeps its scroll position and focus.
  const sig = JSON.stringify([s.IsAdmin, cards.map(c => [c.Key, c.Step, c.Attention ?? '', c.Tab, c.ItemId ?? '', c.PosterUrl ?? '', c.BarItemIds?.[0] ?? ''])]);
  if (row.dataset.sig === sig) {
    for (const c of cards) {
      const el = Array.from(row.querySelectorAll<HTMLElement>('.jdp-row-card')).find(x => x.dataset.key === c.Key);
      if (!el) continue;
      setBar(el.querySelector('.jdp-bar'), c.Step === 'Ready' ? 1 : c.Progress);
      const label = f.posterLabel(c);
      const step = el.querySelector('.jdp-row-step > span');
      if (step && step.textContent !== label) step.textContent = label;
      el.querySelector('.jdp-row-link')?.setAttribute('aria-label', `${f.title(c)}: ${label}`);
    }
    return;
  }
  row.dataset.sig = sig;
  const kept = row.querySelector<HTMLElement>('.jdp-row-scroller')?.scrollLeft ?? 0;
  clear(row);
  const items = h('div', { class: 'jdp-row-items focuscontainer-x' });
  for (const c of cards) items.append(posterCard(c, s.IsAdmin));
  const scroller = h('div', { class: 'padded-left padded-right jdp-row-scroller' }, items);
  row.append(
    h('div', { class: 'sectionTitleContainer sectionTitleContainer-cards padded-left' },
      h('a', { class: 'sectionTitle-link sectionTitleTextButton', attrs: { href: pageHref() } },
        h('h2', { class: 'sectionTitle sectionTitle-cards', text: 'On its way' }), icon('chevron_right'))),
    scrollButtons(scroller),
    scroller);
  scroller.scrollLeft = kept;
}

/**
 * The left/right buttons at the top right of the row, as Jellyfin's own home rows have them (same classes, so
 * themes style them alike); the row itself has no scrollbar. Shown only when the row is wider than the screen.
 */
export function scrollButtons(scroller: HTMLElement): HTMLElement {
  const button = (dir: 'left' | 'right'): HTMLButtonElement => h('button', {
    class: 'emby-scrollbuttons-button paper-icon-button-light',
    attrs: { type: 'button', 'data-direction': dir, title: dir === 'left' ? 'Previous' : 'Next', 'aria-label': dir === 'left' ? 'Previous' : 'Next' },
    on: { click: () => scroller.scrollBy({ left: (dir === 'left' ? -1 : 1) * Math.max(100, scroller.clientWidth * 0.8), behavior: 'smooth' }) },
  }, icon(dir === 'left' ? 'chevron_left' : 'chevron_right')) as HTMLButtonElement;
  const left = button('left');
  const right = button('right');
  const wrap = h('div', { class: 'emby-scrollbuttons padded-right jdp-row-buttons' }, left, right);
  const update = (): void => {
    const max = scroller.scrollWidth - scroller.clientWidth;
    wrap.hidden = max <= 1;
    left.disabled = scroller.scrollLeft <= 1;
    right.disabled = scroller.scrollLeft >= max - 1;
  };
  scroller.addEventListener('scroll', update, { passive: true });
  if (typeof ResizeObserver !== 'undefined') new ResizeObserver(update).observe(scroller);
  requestAnimationFrame(update);
  return wrap;
}

export function visible(): boolean {
  const row = document.querySelector<HTMLElement>(`.${ROW}`);
  if (!row || row.closest('.hide')) return false;
  const r = row.getBoundingClientRect();
  return r.height > 0 && r.bottom > 0 && r.top < window.innerHeight;
}

export function start(): void {
  store.subscribe(() => draw());
  store.watch(visible);
}

export { draw as refresh };
