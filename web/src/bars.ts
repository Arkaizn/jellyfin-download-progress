// Progress bars on posters: every card in the page whose item belongs to a running download.
import { h } from './dom';
import * as f from './format';
import { bar, setBar } from './page';
import * as store from './store';
import type { Card, ItemsResponse } from './types';

const ATTR = 'data-jdp-bar';
let byId = new Map<string, Card>();

export function index(s: ItemsResponse): Map<string, Card> {
  const m = new Map<string, Card>();
  for (const c of s.Items) for (const id of c.BarItemIds ?? []) m.set(f.normId(id), c);
  return m;
}

/** Adds, updates or removes the bars; safe to call as often as the page changes. */
export function decorate(root: ParentNode = document): void {
  for (const el of Array.from(root.querySelectorAll<HTMLElement>(`[${ATTR}]`))) {
    const id = el.getAttribute(ATTR) ?? '';
    const cardEl = el.closest<HTMLElement>('[data-id]');
    if (!byId.has(id) || !cardEl || f.normId(cardEl.dataset.id ?? '') !== id) el.remove();
  }

  for (const cardEl of Array.from(root.querySelectorAll<HTMLElement>('.card[data-id]'))) {
    if (cardEl.closest('.jdp-home-row')) continue; // the row draws its own
    const id = f.normId(cardEl.dataset.id ?? '');
    const c = byId.get(id);
    if (!c) continue;
    const host = cardEl.querySelector<HTMLElement>('.cardScalable') ?? cardEl.querySelector<HTMLElement>('.cardImageContainer');
    if (!host) continue;
    let overlay = host.querySelector<HTMLElement>(`:scope > [${ATTR}]`);
    const label = f.posterLabel(c);
    const key = `${c.Step}|${c.Attention ?? ''}`;
    if (overlay?.dataset.state === key) {
      // same step: only the numbers move
      setBar(overlay.querySelector('.jdp-bar'), c.Step === 'Ready' ? 1 : c.Progress);
      const text = overlay.querySelector('.jdp-poster-label');
      if (text && text.textContent !== label) text.textContent = label;
      overlay.title = label;
      continue;
    }
    overlay?.remove();
    overlay = poster(c, label);
    overlay.setAttribute(ATTR, id);
    overlay.dataset.state = key;
    host.append(overlay);
  }
}

export function poster(c: Card, label: string): HTMLElement {
  const t = f.tone(c);
  return h('div', { class: `jdp-poster jdp-tone-${t}`, attrs: { title: label } },
    h('span', { class: 'jdp-poster-label', text: label }),
    bar(c.Step === 'Ready' ? 1 : c.Progress, t));
}

/** A bar is on screen: that counts as watching. */
export function visible(): boolean {
  for (const el of Array.from(document.querySelectorAll<HTMLElement>(`[${ATTR}]`))) {
    if (el.closest('.hide')) continue;
    const r = el.getBoundingClientRect();
    if (r.width > 0 && r.bottom > 0 && r.top < window.innerHeight) return true;
  }
  return false;
}

export function start(): void {
  store.subscribe(s => {
    byId = index(s);
    decorate();
  });
  store.watch(visible);
}
