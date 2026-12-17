// @vitest-environment jsdom
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { LibraryScan } from '../src/types';

const state: { list: LibraryScan[] } = { list: [] };
vi.mock('../src/api', () => ({
  libraryScans: vi.fn(async () => state.list),
  startScan: vi.fn(async () => state.list),
  cancelScan: vi.fn(async () => state.list),
  stopFullScan: vi.fn(async () => state.list),
}));

import * as api from '../src/api';
import { chipText, create, NO_ABORT } from '../src/libscan';

const lib = (o: Partial<LibraryScan> = {}): LibraryScan => ({ Id: 'm', Name: 'Movies', Scanning: true, Percent: 36, Since: new Date(Date.now() - 4000).toISOString(), ...o });
const flush = async (): Promise<void> => { for (let i = 0; i < 5; i++) await Promise.resolve(); };
async function open(list: LibraryScan[]): Promise<ReturnType<typeof create>> {
  state.list = list;
  const s = create();
  await flush();
  return s;
}
const chip = (s: ReturnType<typeof create>, id = 'm'): HTMLElement => s.chips.querySelector<HTMLElement>(`[data-lib="${id}"]`) as HTMLElement;

describe('library scan chips', () => {
  beforeEach(() => { vi.clearAllMocks(); });

  it('chip texts: percent, queued, aborting, done and aborted', () => {
    const c = { name: 'Movies', start: 1000, pct: 36.7, done: 0 };
    expect(chipText(c, 5000)).toBe('Movies: 36 % · 0:04');
    expect(chipText({ ...c, pct: null }, 5000)).toBe('Movies: scanning… · 0:04');
    expect(chipText({ ...c, queued: true }, 5000)).toBe('Movies: queued');
    expect(chipText({ ...c, aborting: true }, 5000)).toBe('Movies: aborting…');
    expect(chipText({ ...c, done: 8000 }, 9000)).toBe('Movies: done (0:07)');
    expect(chipText({ ...c, done: 8000, aborted: true }, 9000)).toBe('Movies: aborted (0:07)');
  });

  it('a scan started here has an abort button that names the library and aborts only it', async () => {
    const s = await open([lib({ CanAbort: true }), lib({ Id: 's', Name: 'Shows', Queued: true, CanAbort: true, Percent: null })]);
    const btn = chip(s).querySelector<HTMLButtonElement>('.jdp-libscan-abort');
    expect(btn?.getAttribute('aria-label')).toBe('Abort scan of Movies');
    expect(chip(s, 's').querySelector('.jdp-libscan-abort')?.getAttribute('aria-label')).toBe('Abort scan of Shows');
    expect(chip(s, 's').textContent).toContain('Shows: queued');
    expect(chip(s).hasAttribute('title')).toBe(false);

    state.list = [lib({ CanAbort: false, Aborting: true }), lib({ Id: 's', Name: 'Shows', Queued: true, CanAbort: true, Percent: null })];
    btn?.click();
    await flush();
    expect(api.cancelScan).toHaveBeenCalledWith('m');
    expect(chip(s).textContent).toContain('Movies: aborting…');
    expect(chip(s).querySelector('.jdp-libscan-abort')).toBeNull(); // told once
    s.stop();
  });

  it('after the abort the chip reads aborted, like done; a scan that finished first reads done', async () => {
    const s = await open([lib({ CanAbort: true }), lib({ Id: 's', Name: 'Shows', CanAbort: true })]);
    state.list = [lib({ Scanning: false, Percent: null, Aborted: true }), lib({ Id: 's', Name: 'Shows', Scanning: false, Percent: null })];
    chip(s).querySelector<HTMLButtonElement>('.jdp-libscan-abort')?.click();
    await flush();
    expect(chip(s).textContent).toMatch(/^Movies: aborted \(0:0\d\)$/);
    expect(chip(s).classList.contains('jdp-libscan-aborted')).toBe(true);
    expect(chip(s).querySelector('.jdp-libscan-abort')).toBeNull();
    expect(chip(s, 's').textContent).toMatch(/^Shows: done \(0:0\d\)$/);
    expect(chip(s, 's').classList.contains('jdp-libscan-aborted')).toBe(false);
    s.stop();
  });

  it('a scan started in Jellyfin has no button and says why', async () => {
    const s = await open([lib()]);
    expect(chip(s).querySelector('.jdp-libscan-abort')).toBeNull();
    expect(chip(s).title).toBe(NO_ABORT);
    expect(s.chips.querySelector('.jdp-libscan-stopfull')).toBeNull();
    s.stop();
  });

  it("Jellyfin's full scan gets one stop control for the whole of it, beside abortable chips of our own", async () => {
    const s = await open([lib({ FullScan: true }), lib({ Id: 's', Name: 'Shows', FullScan: true }), lib({ Id: 'a', Name: 'Anime', CanAbort: true })]);
    const stops = s.chips.querySelectorAll<HTMLButtonElement>('.jdp-libscan-stopfull');
    expect(stops.length).toBe(1);
    expect(stops[0].textContent).toBe("Stop Jellyfin's full scan");
    expect(chip(s).querySelector('.jdp-libscan-abort')).toBeNull();
    expect(chip(s, 'a').querySelector('.jdp-libscan-abort')).not.toBeNull();

    state.list = [lib({ Scanning: false, Percent: null }), lib({ Id: 's', Name: 'Shows', Scanning: false, Percent: null }), lib({ Id: 'a', Name: 'Anime', CanAbort: true })];
    stops[0].click();
    await flush();
    expect(api.stopFullScan).toHaveBeenCalledTimes(1);
    expect(s.chips.querySelector('.jdp-libscan-stopfull')).toBeNull();
    s.stop();
  });
});
