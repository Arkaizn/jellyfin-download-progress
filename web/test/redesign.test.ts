import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { card, state } from './fixtures';
import type { Card, ItemsResponse } from '../src/types';

const action = vi.fn();
const targets = vi.fn();
vi.mock('../src/api', () => ({
  signedIn: () => true,
  session: () => 't',
  itemImage: (id: string) => `/Items/${id}/Images/Primary`,
  url: (p: string) => `http://jf.local/${p}`,
  items: vi.fn(),
  count: vi.fn(async () => ({ Active: 0, Mine: 0, Version: 0 })),
  action: (...a: unknown[]) => action(...a),
  targets: (...a: unknown[]) => targets(...a),
  bulk: vi.fn(),
  libraryScans: vi.fn(async () => []),
  startScan: vi.fn(async () => []),
}));

let version = 100;
let root: HTMLElement;

async function show(items: Card[], extra: Partial<ItemsResponse> = {}, isAdmin = true): Promise<void> {
  const store = await import('../src/store');
  store.publish({ ...state(items, isAdmin), ...extra, Version: ++version });
}

const tick = (): Promise<void> => new Promise(r => setTimeout(r, 0));
const labels = (el: ParentNode = root): string[] => Array.from(el.querySelectorAll('.jdp-card-actions > button, .jdp-card-actions > .jdp-more > button'))
  .map(b => b.textContent?.trim() ?? '');

beforeEach(async () => {
  document.body.replaceChildren();
  root = document.createElement('div');
  document.body.append(root);
  const page = await import('../src/page');
  page.mount(root);
  action.mockReset();
  targets.mockReset();
});

afterEach(() => {
  document.querySelectorAll('dialog').forEach(d => d.remove());
});

describe('card head', () => {
  it('links poster, title and the Jellyfin pill only to a real item', async () => {
    await show([
      card({ Key: 'ready', Step: 'Ready', Tab: 'Ready', ItemId: 'film1' }),
      card({ Key: 'lib', Step: 'Downloading', LibraryItemId: 'series1', Kind: 'season', Season: 2 }),
      card({ Key: 'none', Step: 'Downloading' }),
    ]);
    const active = (key: string): HTMLElement => root.querySelector<HTMLElement>(`.jdp-card[data-key="${key}"]`)!;
    expect(active('lib').querySelector('.jdp-cover-link')?.getAttribute('href')).toBe('#/details?id=series1');
    expect(active('lib').querySelector('.jdp-card-title-link')?.getAttribute('href')).toBe('#/details?id=series1');
    expect(active('lib').querySelector('.jdp-quick-jf button')?.getAttribute('aria-label')).toBe('Open in Jellyfin');
    expect(active('none').querySelector('a')).toBeNull();
    expect(active('none').querySelector('.jdp-quick-jf')).toBeNull();
    root.querySelectorAll<HTMLElement>('.jdp-tabs button')[3]!.click();
    expect(active('ready').querySelector('.jdp-card-title-link')?.getAttribute('href')).toBe('#/details?id=film1');
  });

  it("the requester's own card in a library they cannot open: a note, no links, no Jellyfin pill", async () => {
    await show([card({ Key: 'na', Mine: true, NoAccess: true, Step: 'Ready', Tab: 'Ready', PosterUrl: 'https://image.tmdb.org/t/p/w342/x.jpg' })], {}, false);
    root.querySelectorAll<HTMLElement>('.jdp-tabs button')[3]!.click();
    const el = root.querySelector('.jdp-card')!;
    expect(el.querySelector('.jdp-noaccess')?.textContent).toBe("This title went into a library you don't have access to. Ask the admin for access.");
    expect(el.querySelector('a')).toBeNull();
    expect(el.querySelector('.jdp-quick-jf')).toBeNull();
    expect(el.textContent).not.toMatch(/Movies|Anime/);
  });

  it('shows the eight-step chain with only the current step as a pill', async () => {
    await show([card({ Step: 'Downloading' })]);
    const steps = Array.from(root.querySelectorAll('.jdp-chain li:not(.jdp-chain-sep)')).map(li => li.textContent);
    expect(steps).toEqual(['Requested', 'Approved', 'Searching', 'Downloading', 'Unpacking', 'Importing', 'Adding to Jellyfin', 'Ready']);
    expect(root.querySelectorAll('.jdp-chain-pill')).toHaveLength(1);
    expect(root.querySelector('.jdp-chain-pill')?.classList.contains('jdp-pill-work')).toBe(true);
    expect(root.querySelector('.jdp-chain li[title]')?.getAttribute('title')).toBe('Someone asked for it in Seerr');
  });

  it('admins get the Radarr pill with a Queue segment and the download client pill while it downloads', async () => {
    await show([card({ ArrUrl: 'http://radarr.local/movie/1', ArrQueueUrl: 'http://radarr.local/activity/queue', ClientName: 'SABnzbd', ClientUrl: 'http://sab.local/' })]);
    const open = vi.spyOn(window, 'open').mockImplementation(() => null);
    const main = root.querySelector<HTMLElement>('.jdp-quick-radarr .jdp-quick-main')!;
    expect(main.getAttribute('aria-label')).toBe('Open in Radarr');
    expect(root.querySelector('.jdp-quick-radarr img')?.getAttribute('src')).toBe('http://jf.local/DownloadProgress/Web/logo-radarr.svg');
    main.click(); // first click shows the Queue segment
    expect(open).not.toHaveBeenCalled();
    expect(root.querySelector('.jdp-quick-radarr .jdp-quick-slot, .jdp-quick-radarr.jdp-quick-slot, .jdp-quick-slot.jdp-quick-radarr')?.classList.contains('jdp-quick-open')).toBe(true);
    root.querySelector<HTMLElement>('.jdp-quick-radarr .jdp-quick-extra')!.click();
    expect(open).toHaveBeenCalledWith('http://radarr.local/activity/queue', '_blank', 'noopener,noreferrer');
    root.querySelector<HTMLElement>('.jdp-quick-client .jdp-quick-main')!.click();
    expect(open).toHaveBeenLastCalledWith('http://sab.local/', '_blank', 'noopener,noreferrer');
    open.mockRestore();
  });

  it('normal users get no Radarr or client pill; the calendar pill only with Jellyfin Enhanced\'s calendar', async () => {
    const waiting = card({ Step: 'WaitingForRelease', Tab: 'Waiting', ExpectedRelease: '2027-03-01T00:00:00Z', ArrUrl: 'http://radarr.local/movie/1' });
    await show([waiting], {}, false);
    root.querySelectorAll<HTMLElement>('.jdp-tabs button')[2]!.click();
    expect(root.querySelector('.jdp-quick-radarr')).toBeNull();
    expect(root.querySelector('.jdp-quick-calendar')).toBeNull();
    await show([waiting], { CalendarUrl: '#/calendar' }, false);
    root.querySelector<HTMLElement>('.jdp-quick-calendar .jdp-quick-main')!.click();
    expect(location.hash).toBe('#/calendar');
  });

  it('the calendar pill names the kind of release and is left out for an estimate', async () => {
    const iso = '2027-03-01T00:00:00Z';
    const w = (Key: string, o: Partial<Card> = {}): Card => card({ Key, Step: 'WaitingForRelease', Tab: 'Waiting', ExpectedRelease: iso, ...o });
    await show([w('digital', { ExpectedReleaseKind: 'Digital' }), w('physical', { ExpectedReleaseKind: 'Physical' }), w('estimated', { ExpectedReleaseKind: 'Estimated' }), w('series', { Kind: 'season', Season: 2 }),
      w('cinema', { ExpectedRelease: undefined, CinemaRelease: iso })], { CalendarUrl: '#/calendar' });
    root.querySelectorAll<HTMLElement>('.jdp-tabs button')[2]!.click();
    const d = new Date(iso).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
    const tip = (key: string): string | null => root.querySelector(`.jdp-card[data-key="${key}"] .jdp-quick-calendar .jdp-quick-main`)?.getAttribute('aria-label') ?? null;
    expect(root.querySelectorAll('.jdp-card')).toHaveLength(5);
    expect(tip('digital')).toBe(`Show in calendar (digital release ${d})`);
    expect(tip('physical')).toBe(`Show in calendar (physical release ${d})`);
    expect(tip('series')).toBe(`Show in calendar (${d})`);
    expect(tip('estimated')).toBeNull();
    expect(tip('cinema')).toBeNull();
  });
});

describe('admin buttons', () => {
  it('healthy download: Pause plus "…" with Blocklist and Remove', async () => {
    await show([card({ Downloads: [{ Client: 'SABnzbd' }] })]);
    expect(labels()).toEqual(['Pause', '']);
    root.querySelector<HTMLElement>('.jdp-card .jdp-more-toggle')!.click();
    expect(Array.from(root.querySelectorAll('.jdp-card .jdp-more-item')).map(b => b.textContent)).toEqual(['Blocklist and search', 'Remove download']);
  });

  it('a stalled download: Retry first, risky buttons shown, red ones last', async () => {
    await show([card({ Stalled: true, Downloads: [{}] })]);
    expect(labels()).toEqual(['Retry (blocklist and search)', 'Pause', 'Remove download']);
  });

  it('import blocked: the Radarr queue before Retry', async () => {
    await show([card({ Step: 'Importing', Attention: 'ImportBlocked', ArrQueueUrl: 'http://radarr.local/activity/queue', Downloads: [{}] })]);
    expect(labels()).toEqual(['Open Radarr queue', 'Retry (blocklist and search)', 'Remove download']);
  });

  it('searching: Search again, Put on hold and "Search again in ▾"; not found: Keep waiting ▾ in its own section', async () => {
    await show([card({ Key: 's', Step: 'Searching', Downloads: [] }), card({ Key: 'nf', Step: 'Searching', Attention: 'NoReleaseFound', Downloads: [] })]);
    const s = root.querySelector<HTMLElement>('.jdp-card[data-key="s"]')!;
    expect(labels(s)).toEqual(['Search again', 'Put on hold', 'Search again in']);
    const nf = root.querySelector<HTMLElement>('.jdp-card[data-key="nf"]')!;
    expect(labels(nf)).toEqual(['Search again', 'Remove request', 'Keep waiting']);
    expect(root.querySelector('.jdp-group-title')?.textContent).toBe('Not found (1)');
    expect(nf.querySelector('.jdp-chain-pill')?.textContent).toBe('Not found');
    expect(nf.querySelector('.jdp-chain-pill')?.classList.contains('jdp-pill-warn')).toBe(true);
  });

  it('not monitored: no buttons, only the label', async () => {
    await show([card({ Step: 'Searching', Tab: 'Requested', Attention: 'NotMonitored' })]);
    root.querySelectorAll<HTMLElement>('.jdp-tabs button')[1]!.click();
    expect(labels()).toEqual([]);
    expect(root.querySelector('.jdp-chain-pill')?.textContent).toBe('In Radarr, not monitored');
  });

  it('Esc closes a drop-down also with the focus on its toggle', async () => {
    await show([card({ Key: 's', Step: 'Searching', Downloads: [] })]);
    const toggle = root.querySelector<HTMLElement>('.jdp-drop-toggle')!;
    toggle.click();
    toggle.focus();
    const menu = root.querySelector('.jdp-card .jdp-more-menu');
    expect(menu?.hasAttribute('hidden')).toBe(false);
    toggle.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(menu?.hasAttribute('hidden')).toBe(true);
  });
});

describe('running an action', () => {
  it('names the risky action on the confirm button, shows no success text and keeps errors', async () => {
    await show([card({ Stalled: true, Downloads: [{}] })]);
    let answer!: (r: { Ok: boolean; Message: string }) => void;
    action.mockReturnValue(new Promise(r => { answer = r; }));
    Array.from(root.querySelectorAll<HTMLElement>('.jdp-action')).find(b => b.textContent === 'Remove download')!.click();
    const yes = document.querySelector<HTMLElement>('dialog .button-submit')!;
    expect(yes.textContent).toBe('Remove download');
    expect(yes.classList.contains('jdp-yes-danger')).toBe(true);
    expect(document.activeElement?.textContent).toBe('Cancel');
    yes.click();
    await tick();
    const busy = root.querySelector('.jdp-busy');
    expect(busy?.textContent).toContain('Remove download');
    expect(root.querySelector('.jdp-result')).toBeNull();
    answer({ Ok: false, Message: "Can't delete, there are already downloaded files." });
    await tick();
    expect(root.querySelector('.jdp-busy')).toBeNull();
    expect(root.querySelector('.jdp-result.jdp-fail')?.textContent).toBe("Can't delete, there are already downloaded files.");
  });

  it('a card that leaves the tab after an action gets the "moved to" toast', async () => {
    const c = card({ Key: 's', Step: 'Searching', Downloads: [] });
    await show([c]);
    action.mockResolvedValue({ Ok: true, Message: 'on hold.' });
    Array.from(root.querySelectorAll<HTMLElement>('.jdp-action')).find(b => b.textContent === 'Put on hold')!.click();
    document.querySelector<HTMLElement>('dialog .button-submit')!.click();
    await tick();
    await tick();
    expect(root.querySelector('.jdp-result')).toBeNull();
    await show([{ ...c, Step: 'WaitingForRelease', Tab: 'Waiting', OnHold: true }]);
    expect(document.querySelector('.jdp-toast')?.textContent).toBe('Tears of Steel (2012) moved to Waiting.');
  });

  it('Approve with several root folders asks for one and sends it', async () => {
    await show([card({ Key: 'p', Step: 'PendingApproval', Tab: 'Requested' })]);
    root.querySelectorAll<HTMLElement>('.jdp-tabs button')[1]!.click();
    targets.mockResolvedValue({ Folders: [
      { Name: 'movies', Path: '/media/movies', Profile: 'HD-1080p', ProfileId: 4, Suggested: false },
      { Name: 'anime-movies', Path: '/media/anime-movies', Profile: 'Anime', ProfileId: 7, Suggested: true },
    ], Profiles: [{ Id: 1, Name: 'Any' }, { Id: 4, Name: 'HD-1080p' }, { Id: 7, Name: 'Anime' }] });
    action.mockResolvedValue({ Ok: true, Message: 'approved' });
    Array.from(root.querySelectorAll<HTMLElement>('.jdp-action')).find(b => b.textContent === 'Approve')!.click();
    await tick();
    const dlg = document.querySelector('dialog.jdp-approve')!;
    expect(Array.from(dlg.querySelectorAll('.jdp-approve-name')).map(e => e.textContent)).toEqual(['movies', 'anime-movies (suggested)']);
    expect(dlg.querySelector<HTMLInputElement>('input:checked')?.value).toBe('/media/anime-movies');
    const select = dlg.querySelector<HTMLSelectElement>('select.jdp-approve-select')!;
    expect(Array.from(select.options).map(o => o.textContent)).toEqual(['Any', 'HD-1080p', 'Anime (default for this folder)']);
    expect(select.value).toBe('7');
    // a profile picked by hand, then another folder: the profile follows the folder again
    select.value = '1';
    select.dispatchEvent(new Event('change'));
    dlg.querySelector<HTMLInputElement>('input[value="/media/movies"]')!.click();
    expect(select.value).toBe('4');
    select.value = '1';
    dlg.querySelector<HTMLElement>('.button-submit')!.click();
    await tick();
    expect(action).toHaveBeenCalledWith('p', 'Approve', undefined, '/media/movies', 1);
  });

  it('Approve without profiles from the server names the folder default only', async () => {
    await show([card({ Key: 'p', Step: 'PendingApproval', Tab: 'Requested' })]);
    root.querySelectorAll<HTMLElement>('.jdp-tabs button')[1]!.click();
    targets.mockResolvedValue({ Folders: [
      { Name: 'movies', Path: '/media/movies', Profile: 'HD-1080p', ProfileId: 4, Suggested: true },
      { Name: 'anime-movies', Path: '/media/anime-movies', Profile: 'Anime', ProfileId: 7, Suggested: false },
    ], Profiles: [] });
    action.mockResolvedValue({ Ok: true, Message: 'approved' });
    Array.from(root.querySelectorAll<HTMLElement>('.jdp-action')).find(b => b.textContent === 'Approve')!.click();
    await tick();
    const dlg = document.querySelector('dialog.jdp-approve')!;
    expect(dlg.querySelector('select')).toBeNull();
    expect(dlg.querySelector('.jdp-approve-profile')?.textContent).toBe('Quality profile: HD-1080p (default for this folder)');
    dlg.querySelector<HTMLElement>('.button-submit')!.click();
    await tick();
    expect(action).toHaveBeenCalledWith('p', 'Approve', undefined, '/media/movies', undefined);
  });

  it('Approve with one folder is a plain confirm', async () => {
    await show([card({ Key: 'p', Step: 'PendingApproval', Tab: 'Requested' })]);
    root.querySelectorAll<HTMLElement>('.jdp-tabs button')[1]!.click();
    targets.mockResolvedValue({ Folders: [{ Name: 'movies', Path: '/media/movies', Profile: 'HD-1080p', ProfileId: 4, Suggested: true }], Profiles: [{ Id: 4, Name: 'HD-1080p' }] });
    action.mockResolvedValue({ Ok: true, Message: 'approved' });
    Array.from(root.querySelectorAll<HTMLElement>('.jdp-action')).find(b => b.textContent === 'Approve')!.click();
    await tick();
    expect(document.querySelector('dialog.jdp-approve')).toBeNull();
    document.querySelector<HTMLElement>('dialog .button-submit')!.click();
    await tick();
    expect(action).toHaveBeenCalledWith('p', 'Approve', undefined, undefined, undefined);
  });
});

describe('step slide', () => {
  it('slides the pill outline when the step changes on an open page', async () => {
    const c = card({ Key: 'm', Step: 'Downloading', Downloads: [{}] });
    await show([c]);
    await show([{ ...c, Step: 'Unpacking' }]);
    expect(root.querySelector('.jdp-chain-slide')).not.toBeNull();
    expect(root.querySelector('.jdp-chain-pill')?.classList.contains('jdp-pill-sliding')).toBe(true);
  });
});
