// Quick-open pills at the top right of a card: a round icon that grows to the left into a pill with its label on
// hover or focus. With two targets, the first click adds the second one as an extra segment on the left of the
// same pill; the first target stays under the pointer. On touch screens there is no hover: the first tap opens.
import { h, icon } from './dom';

export interface QuickTarget { text: string; label: string; go: () => void }
interface Slot extends HTMLElement { jdpSize?: () => void }

/** A phone or tablet: no hover growth, a tap opens the pill first. */
export function touch(): boolean {
  return typeof matchMedia === 'function' && matchMedia('(hover: none)').matches;
}

/** `logo` is an image address, or `icon:<material icon name>`. */
export function quick(kind: string, logo: string, targets: [QuickTarget, ...QuickTarget[]]): HTMLElement {
  const first = targets[0];
  const slot: Slot = h('div', { class: `jdp-quick-slot jdp-quick-${kind}` });
  // invisible hit area around the pill, larger than the icon, so it reacts before the pointer is exactly on it
  const hit = h('div', { class: 'jdp-quick-hit' });
  const pill = h('div', { class: 'jdp-quick-pill' });
  const main = h('button', { class: 'jdp-quick-seg jdp-quick-main', attrs: { type: 'button', 'aria-label': first.text } },
    h('span', { class: 'jdp-quick-label', text: first.label }),
    logo.startsWith('icon:') ? icon(logo.slice(5), 'jdp-quick-logo jdp-quick-icon') : h('img', { class: 'jdp-quick-logo', attrs: { src: logo, alt: '' } }));
  let extra: HTMLButtonElement | null = null;
  // closed = the icon; wide (hover, focus) = label + icon; open = second target + label + icon
  const size = (): void => {
    const open = slot.classList.contains('jdp-quick-open');
    const wide = open || (!touch() && (hit.matches(':hover') || slot.contains(document.activeElement)));
    slot.classList.toggle('jdp-quick-wide', wide);
    slot.style.width = wide ? `${main.offsetWidth + (open && extra ? extra.offsetWidth : 0)}px` : '';
  };
  slot.jdpSize = size;
  const second = targets[1];
  if (second) {
    extra = h('button', { class: 'jdp-quick-seg jdp-quick-extra', text: second.label, attrs: { type: 'button', tabindex: '-1', 'aria-label': second.text } });
    extra.addEventListener('click', () => { closeQuick(); second.go(); });
    main.setAttribute('aria-expanded', 'false');
    main.addEventListener('click', () => {
      if (slot.classList.contains('jdp-quick-open')) { closeQuick(); first.go(); return; }
      closeQuick();
      slot.classList.add('jdp-quick-open');
      main.setAttribute('aria-expanded', 'true');
      if (extra) extra.tabIndex = 0;
      size();
      window.setTimeout(() => {
        document.addEventListener('click', outside, true);
        document.addEventListener('keydown', esc, true);
      });
    });
    pill.append(extra);
  } else if (touch()) {
    // one target on touch: the first tap shows the label, the second opens
    main.addEventListener('click', () => {
      if (slot.classList.contains('jdp-quick-open')) { closeQuick(); first.go(); return; }
      closeQuick();
      slot.classList.add('jdp-quick-open');
      size();
      window.setTimeout(() => {
        document.addEventListener('click', outside, true);
        document.addEventListener('keydown', esc, true);
      });
    });
  } else {
    main.addEventListener('click', () => first.go());
  }
  pill.append(main);
  hit.addEventListener('mouseenter', () => { if (!touch()) size(); });
  slot.addEventListener('focusin', size);
  slot.addEventListener('focusout', () => window.setTimeout(size));
  hit.addEventListener('mouseleave', () => {
    if (slot.classList.contains('jdp-quick-open')) window.setTimeout(() => { if (!hit.matches(':hover')) closeQuick(); }, 400);
    else size();
  });
  // a click in the margin goes to the segment straight above or below it, or the nearest one
  hit.addEventListener('click', e => {
    if (slot.contains(e.target as Node)) return;
    const sr = slot.getBoundingClientRect();
    const segs = Array.from(pill.querySelectorAll<HTMLElement>('.jdp-quick-seg')).filter(sg => sg.getBoundingClientRect().right > sr.left + 1);
    const dist = (sg: HTMLElement): number => {
      const r = sg.getBoundingClientRect();
      return e.clientX < r.left ? r.left - e.clientX : e.clientX > r.right ? e.clientX - r.right : 0;
    };
    segs.sort((a, b) => dist(a) - dist(b));
    segs[0]?.click();
  });
  slot.append(pill);
  hit.append(slot);
  return hit;
}

function outside(e: Event): void {
  if (!(e.target as Element | null)?.closest?.('.jdp-quick-open')) closeQuick();
}

function esc(e: KeyboardEvent): void {
  if (e.key === 'Escape') closeQuick();
}

/** Closes every open pill. */
export function closeQuick(): void {
  document.querySelectorAll<Slot>('.jdp-quick-open').forEach(sl => {
    sl.classList.remove('jdp-quick-open');
    sl.querySelector('.jdp-quick-main')?.setAttribute('aria-expanded', 'false');
    const x = sl.querySelector<HTMLElement>('.jdp-quick-extra');
    if (x) x.tabIndex = -1;
    sl.jdpSize?.();
  });
  document.removeEventListener('click', outside, true);
  document.removeEventListener('keydown', esc, true);
}

/**
 * Keeps the title line clear of the pinned pills and time note at their widest (a pill opened with both targets),
 * so an open pill never covers the title or the size. "next episode" moves to its own line when it does not fit.
 */
export function fitHeads(root: ParentNode): void {
  for (const hd of Array.from(root.querySelectorAll<HTMLElement>('.jdp-card-head'))) {
    const end = hd.querySelector<HTMLElement>('.jdp-head-end');
    const line = hd.querySelector<HTMLElement>('.jdp-title-line');
    if (!end || !line) continue;
    if (getComputedStyle(end).position !== 'absolute') { line.style.paddingRight = ''; continue; }
    if (end.querySelector('.jdp-quick-wide')) continue;
    let grow = 0;
    for (const sl of Array.from(end.querySelectorAll<HTMLElement>('.jdp-quick-slot'))) {
      const m = sl.querySelector<HTMLElement>('.jdp-quick-main');
      const x = sl.querySelector<HTMLElement>('.jdp-quick-extra');
      grow = Math.max(grow, (m?.offsetWidth ?? 0) + (x?.offsetWidth ?? 0) - sl.offsetWidth);
    }
    line.style.paddingRight = `${end.offsetWidth + grow + 12}px`;
  }
  for (const nx of Array.from(root.querySelectorAll<HTMLElement>('.jdp-title-line .jdp-next'))) {
    const line = nx.parentElement;
    const title = line?.querySelector<HTMLElement>('.jdp-card-title');
    if (!line || !title || nx.offsetTop <= title.offsetTop + 4) continue;
    const body = line.closest('.jdp-card-body');
    const head = body?.querySelector('.jdp-card-head');
    if (!body || !head) continue;
    let bits = body.querySelector('.jdp-card-line');
    if (!bits) {
      bits = h('p', { class: 'jdp-card-line' });
      head.after(bits);
    }
    nx.className = 'jdp-bit jdp-next';
    bits.append(nx);
  }
}

// ---------------------------------------------------------------- the step pill slides to its new place

interface PillAt { i: number; r: { left: number; top: number; width: number; height: number } }

const pillIndex = (p: Element): number => Array.from(p.parentElement?.querySelectorAll('li:not(.jdp-chain-sep):not(.jdp-chain-slide)') ?? []).indexOf(p);
const relRect = (el: Element, box: Element): PillAt['r'] => {
  const a = el.getBoundingClientRect();
  const b = box.getBoundingClientRect();
  return { left: a.left - b.left, top: a.top - b.top, width: a.width, height: a.height };
};

/** Where each card's step pill is now, by card key (call before a card is redrawn). */
export function pillsBefore(cards: Iterable<HTMLElement>): Map<string, PillAt> {
  const m = new Map<string, PillAt>();
  for (const li of cards) {
    const p = li.querySelector('.jdp-chain-pill');
    const key = li.dataset.key;
    if (p?.parentElement && key) m.set(key, { i: pillIndex(p), r: relRect(p, p.parentElement) });
  }
  return m;
}

/** Slides the pill outline of every given card whose pill moved or changed its width (240 ms, ease-out). */
export function slidePills(cards: Iterable<HTMLElement>, before: Map<string, PillAt>): void {
  if (typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  for (const li of cards) {
    const old = li.dataset.key ? before.get(li.dataset.key) : undefined;
    const p = li.querySelector<HTMLElement>('.jdp-chain-pill');
    const ol = p?.parentElement;
    if (!old || !p || !ol) continue;
    const to = relRect(p, ol);
    if (old.i === pillIndex(p) && Math.abs(old.r.width - to.width) < 1 && Math.abs(old.r.left - to.left) < 1) continue;
    const cs = getComputedStyle(p);
    const ov = h('li', { class: 'jdp-chain-slide', attrs: { 'aria-hidden': 'true', role: 'presentation' } });
    const place = (r: PillAt['r']): void => {
      ov.style.left = `${r.left}px`;
      ov.style.top = `${r.top}px`;
      ov.style.width = `${r.width}px`;
      ov.style.height = `${r.height}px`;
    };
    place(old.r);
    ov.style.borderColor = cs.borderTopColor;
    ov.style.background = cs.backgroundColor;
    ov.style.borderRadius = cs.borderTopLeftRadius;
    p.classList.add('jdp-pill-sliding');
    ol.append(ov);
    ov.getBoundingClientRect(); // start from the old place
    ov.classList.add('jdp-chain-slide-go');
    place(to);
    const end = (): void => { ov.remove(); p.classList.remove('jdp-pill-sliding'); };
    ov.addEventListener('transitionend', end, { once: true });
    window.setTimeout(end, 400);
  }
}
