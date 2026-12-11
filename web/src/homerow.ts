// The "On its way" row on the home screen: own titles first, then the others.
import * as api from './api';
import { clear, h, icon } from './dom';
import * as f from './format';
import { pageHref } from './page';
import { bar } from './page';
import * as store from './store';
import type { Card } from './types';

const ROW = 'jdp-home-row';

export function order(cards: Card[]): Card[] {
  const rank = (c: Card): number => (c.Tab === 'Ready' ? 2 : 0) + (c.Mine ? 0 : 1);
  return [...cards].sort((a, b) => rank(a) - rank(b));
}

function homeSections(): HTMLElement | null {
  return document.querySelector<HTMLElement>('.homePage:not(.hide) .sections');
}

function rowBar(c: Card): HTMLElement {
  const t = f.tone(c);
  return h('div', { class: `jdp-poster jdp-poster-bare jdp-tone-${t}` }, bar(c.Step === 'Ready' ? 1 : c.Progress, t));
}

function posterCard(c: Card): HTMLElement {
  const id = c.ItemId ?? c.BarItemIds?.[0];
  const src = id ? api.itemImage(id, 360) : c.PosterUrl;
  const img = src ? h('img', { class: 'jdp-row-img', attrs: { src, alt: '', loading: 'lazy', decoding: 'async' } }) : icon(c.Kind === 'movie' ? 'movie' : 'tv', 'jdp-row-icon');
  return h('div', { class: 'card overflowPortraitCard card-hoverable jdp-row-card', attrs: { 'data-key': c.Key } },
    h('div', { class: 'cardBox cardBox-bottompadded' },
      h('div', { class: 'cardScalable' },
        h('div', { class: 'cardPadder cardPadder-overflowPortrait' }),
        h('a', { class: 'cardImageContainer coveredImage cardContent jdp-row-link', attrs: { href: pageHref(c.Key), 'aria-label': `${f.title(c)}: ${f.posterLabel(c)}` } }, img),
        rowBar(c)),
      h('div', { class: 'cardText cardTextCentered cardText-first', text: c.Kind === 'season' && c.Season != null ? `${c.Title} S${c.Season}` : c.Title }),
      h('div', { class: `cardText cardTextCentered cardText-secondary jdp-row-step jdp-tone-${f.tone(c)}` }, h('span', { text: f.posterLabel(c) }))));
}

function draw(): void {
  const host = homeSections();
  const s = store.current();
  let row = document.querySelector<HTMLElement>(`.${ROW}`);
  if (!host || !s || s.Items.length === 0) {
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

  const sig = s.Version.toString();
  if (row.dataset.version === sig) return;
  row.dataset.version = sig;
  clear(row);
  const items = h('div', { class: 'jdp-row-items focuscontainer-x' });
  for (const c of order(s.Items)) items.append(posterCard(c));
  row.append(
    h('div', { class: 'sectionTitleContainer sectionTitleContainer-cards padded-left' },
      h('a', { class: 'sectionTitle-link sectionTitleTextButton', attrs: { href: pageHref() } },
        h('h2', { class: 'sectionTitle sectionTitle-cards', text: 'On its way' }), icon('chevron_right'))),
    h('div', { class: 'padded-left padded-right jdp-row-scroller' }, items));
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
