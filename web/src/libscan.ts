// Admins: "Scan library ▾" at the top of the Downloads page, and one chip per running library scan
// ("Movies: 36 % · 0:04", then "Movies: done (0:07)" for a few seconds). Polls every second while a scan runs.
import * as api from './api';
import { h, icon } from './dom';
import { moreMenu } from './dialogs';
import type { LibraryScan } from './types';

interface Chip { name: string; start: number; pct: number | null; done: number }

const DONE_SHOWN = 6000;

export interface LibraryScans {
  /** The "Scan library ▾" drop-down. */
  menu: HTMLElement;
  /** The chips; empty and hidden when no scan runs. */
  chips: HTMLElement;
  stop: () => void;
}

/** "m:ss" */
export function elapsed(ms: number): string {
  const sec = Math.max(0, Math.floor(ms / 1000));
  return `${Math.floor(sec / 60)}:${String(sec % 60).padStart(2, '0')}`;
}

export function chipText(c: Chip, now = Date.now()): string {
  if (c.done) return `${c.name}: done (${elapsed(c.done - c.start)})`;
  const time = elapsed(now - c.start);
  return c.pct == null ? `${c.name}: scanning… · ${time}` : `${c.name}: ${Math.floor(c.pct)} % · ${time}`;
}

export function create(): LibraryScans {
  let libs: LibraryScan[] = [];
  const chips = new Map<string, Chip>();
  const box = h('div', { class: 'jdp-libscans', attrs: { role: 'status', 'aria-label': 'Library scans', hidden: '' } });
  let timer = 0;
  let stopped = false;

  const paint = (): void => {
    const now = Date.now();
    for (const [id, c] of chips) if (c.done && now - c.done > DONE_SHOWN) chips.delete(id);
    box.hidden = chips.size === 0;
    // update chips in place; add or drop only when the set changes
    const shown = Array.from(box.children) as HTMLElement[];
    if (shown.length !== chips.size || shown.some((el, i) => el.dataset.lib !== Array.from(chips.keys())[i])) {
      box.replaceChildren(...Array.from(chips, ([id, c]) => h('span', { class: 'jdp-libscan-chip', attrs: { 'data-lib': id } },
        icon('sync', 'jdp-libscan-icon jdp-spin'), h('span', { class: 'jdp-libscan-text' }), h('span', { class: 'jdp-libscan-bar' }))));
    }
    for (const el of Array.from(box.children) as HTMLElement[]) {
      const c = chips.get(el.dataset.lib ?? '');
      if (!c) continue;
      el.classList.toggle('jdp-libscan-done', c.done > 0);
      const ic = el.querySelector('.jdp-libscan-icon');
      if (ic && c.done && ic.classList.contains('sync')) ic.replaceWith(icon('check', 'jdp-libscan-icon'));
      const text = el.querySelector('.jdp-libscan-text');
      if (text) text.textContent = chipText(c, now);
      const bar = el.querySelector<HTMLElement>('.jdp-libscan-bar');
      if (bar) bar.style.width = `${c.done ? 100 : c.pct ?? 0}%`;
    }
  };

  const take = (list: LibraryScan[]): void => {
    libs = list;
    const now = Date.now();
    for (const l of list) {
      const c = chips.get(l.Id);
      if (l.Scanning) {
        const since = l.Since ? Date.parse(l.Since) : NaN;
        if (!c || c.done) chips.set(l.Id, { name: l.Name, start: Number.isNaN(since) ? now : Math.min(since, now), pct: l.Percent ?? null, done: 0 });
        else c.pct = l.Percent ?? c.pct;
      } else if (c && !c.done) {
        c.done = now;
      }
    }
    paint();
    schedule();
  };

  const running = (): boolean => Array.from(chips.values()).some(c => !c.done);

  const poll = (): void => {
    timer = 0;
    if (stopped) return;
    api.libraryScans().then(take, () => schedule());
  };

  function schedule(): void {
    if (stopped || timer) return;
    if (running()) timer = window.setTimeout(poll, 1000);
    else if (chips.size) timer = window.setTimeout(() => { timer = 0; paint(); schedule(); }, 1000); // let "done" fade
  }

  const start = (id?: string): void => {
    api.startScan(id).then(list => { if (list) take(list); }, () => undefined);
  };

  const menu = moreMenu('Scan a library', () => [
    ...libs.map(l => ({ text: l.Name, disabled: l.Scanning, run: () => start(l.Id) })),
    { text: 'All libraries', disabled: libs.length > 0 && libs.every(l => l.Scanning), run: () => start() },
  ]);
  const toggle = menu.querySelector('.jdp-more-toggle');
  if (toggle) {
    toggle.className = 'emby-button raised jdp-libscan-toggle';
    toggle.replaceChildren(icon('sync'), h('span', { text: ' Scan library' }), icon('arrow_drop_down'));
  }
  menu.querySelector('.jdp-more-menu')?.classList.add('jdp-libscan-menu');
  // the library list: read when the page opens, kept fresh while scans run, and again on hover/focus of the button
  const refresh = (): void => { if (!running()) api.libraryScans().then(take, () => undefined); };
  menu.addEventListener('pointerenter', refresh);
  menu.addEventListener('focusin', refresh);
  refresh();

  return {
    menu,
    chips: box,
    stop: () => {
      stopped = true;
      window.clearTimeout(timer);
    },
  };
}
