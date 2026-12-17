// Admins: "Scan library ▾" at the top of the Downloads page, and one chip per running library scan
// ("Movies: 36 % · 0:04", then "Movies: done (0:07)" for a few seconds). Polls every second while a scan runs.
// A scan started here has an abort button on its chip; Jellyfin's own scan of all libraries stops only as a whole.
import * as api from './api';
import { h, icon } from './dom';
import { moreMenu } from './dialogs';
import type { LibraryScan } from './types';

interface Chip { name: string; start: number; pct: number | null; done: number; canAbort?: boolean; queued?: boolean; aborting?: boolean; aborted?: boolean; full?: boolean }

/** Why a chip has no abort button. */
export const NO_ABORT = 'Started in Jellyfin, cannot be aborted here';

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
  if (c.done) return `${c.name}: ${c.aborted ? 'aborted' : 'done'} (${elapsed(c.done - c.start)})`;
  if (c.aborting) return `${c.name}: aborting…`;
  if (c.queued) return `${c.name}: queued`;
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
    const shown = Array.from(box.querySelectorAll<HTMLElement>('.jdp-libscan-chip'));
    if (shown.length !== chips.size || shown.some((el, i) => el.dataset.lib !== Array.from(chips.keys())[i])) {
      box.replaceChildren(...Array.from(chips, ([id]) => h('span', { class: 'jdp-libscan-chip', attrs: { 'data-lib': id } },
        icon('sync', 'jdp-libscan-icon jdp-spin'), h('span', { class: 'jdp-libscan-text' }), h('span', { class: 'jdp-libscan-bar' }))));
    }
    for (const el of Array.from(box.querySelectorAll<HTMLElement>('.jdp-libscan-chip'))) {
      const id = el.dataset.lib ?? '';
      const c = chips.get(id);
      if (!c) continue;
      el.classList.toggle('jdp-libscan-done', c.done > 0);
      el.classList.toggle('jdp-libscan-aborted', c.done > 0 && !!c.aborted);
      const ic = el.querySelector('.jdp-libscan-icon');
      if (ic && c.done && ic.classList.contains('sync')) ic.replaceWith(icon(c.aborted ? 'block' : 'check', 'jdp-libscan-icon'));
      // the abort button: only on a scan started here that still waits or runs
      const abortable = !c.done && !!c.canAbort;
      const btn = el.querySelector('.jdp-libscan-abort');
      if (abortable && !btn) {
        const label = `Abort scan of ${c.name}`;
        el.append(h('button', { class: 'jdp-libscan-abort', attrs: { type: 'button', 'aria-label': label, title: label }, on: { click: () => abort(id) } }, icon('close')));
      } else if (!abortable && btn) {
        btn.remove();
      }
      if (!c.done && !c.canAbort && !c.aborting) el.title = c.full ? 'Part of Jellyfin\'s scan of all libraries' : NO_ABORT;
      else el.removeAttribute('title');
      const text = el.querySelector('.jdp-libscan-text');
      if (text) text.textContent = chipText(c, now);
      const bar = el.querySelector<HTMLElement>('.jdp-libscan-bar');
      if (bar) bar.style.width = `${c.done ? 100 : c.pct ?? 0}%`;
    }
    // Jellyfin's own scan of all libraries: one control for the whole of it
    const full = Array.from(chips.values()).some(c => !c.done && c.full);
    const stopAll = box.querySelector('.jdp-libscan-stopfull');
    if (full && !stopAll) box.append(h('button', { class: 'emby-button raised jdp-libscan-stopfull', text: 'Stop Jellyfin\'s full scan', attrs: { type: 'button' }, on: { click: stopFull } }));
    else if (!full && stopAll) stopAll.remove();
  };

  const take = (list: LibraryScan[]): void => {
    libs = list;
    const now = Date.now();
    for (const l of list) {
      const c = chips.get(l.Id);
      if (l.Scanning) {
        const since = l.Since ? Date.parse(l.Since) : NaN;
        const flags = { canAbort: !!l.CanAbort, queued: !!l.Queued, aborting: !!l.Aborting, full: !!l.FullScan };
        if (!c || c.done) chips.set(l.Id, { name: l.Name, start: Number.isNaN(since) ? now : Math.min(since, now), pct: l.Percent ?? null, done: 0, ...flags });
        else Object.assign(c, flags, { pct: l.Percent ?? c.pct });
      } else if (c && !c.done) {
        c.done = now;
        c.aborted = !!l.Aborted;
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

  // an abort that comes too late changes nothing on the server: the chip then simply ends as done
  function abort(id: string): void {
    api.cancelScan(id).then(list => { if (list) take(list); }, () => undefined);
  }

  function stopFull(): void {
    api.stopFullScan().then(list => { if (list) take(list); }, () => undefined);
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
