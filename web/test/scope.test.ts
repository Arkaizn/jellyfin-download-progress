import { describe, expect, it, vi } from 'vitest';
import { card, state } from './fixtures';

vi.mock('../src/api', () => ({
  signedIn: () => true,
  session: () => 't',
  itemImage: (id: string) => `/Items/${id}/Images/Primary`,
  url: (p: string) => `/${p}`,
  items: vi.fn(),
  count: vi.fn(async () => ({ Active: 0, Mine: 0, Version: 0 })),
  action: vi.fn(),
  libraryScans: vi.fn(async () => []),
  startScan: vi.fn(async () => []),
  targets: vi.fn(async () => ({ Folders: [] })),
}));

const mine = card({ Key: 'movie:1', Title: 'Mine', Mine: true });
const other = card({ Key: 'movie:2', Title: 'Theirs', Mine: false, BarItemIds: ['99999999-2222-3333-4444-555555555555'] });

describe('who sees which card', () => {
  it('shows a normal user only their own requests on the Downloads page, but everyone\'s in the home row', async () => {
    const store = await import('../src/store');
    const page = await import('../src/page');
    const row = await import('../src/homerow');
    const root = document.createElement('div');
    const home = document.createElement('div');
    home.className = 'homePage';
    const sections = document.createElement('div');
    sections.className = 'sections';
    home.append(sections);
    document.body.append(root, home);
    page.mount(root);
    row.start();
    let count = -1;
    store.onCount(n => { count = n; });

    store.publish(state([mine, other], false));
    const titles = [...root.querySelectorAll('.jdp-card-title')].map(e => e.textContent);
    expect(titles).toEqual(['Mine (2012)']);
    expect(root.querySelector('.jdp-scope')).toBeNull();
    expect(home.querySelector('.jdp-home-row')?.textContent).toContain('Theirs');
    const links = [...home.querySelectorAll<HTMLElement>('.jdp-row-card')].map(el => [el.dataset.key, el.querySelector('a')?.getAttribute('href') ?? null]);
    expect(links).toContainEqual(['movie:2', '#/details?id=99999999-2222-3333-4444-555555555555']);
    expect(links.find(l => l[0] === 'movie:1')?.[1]).toContain('movie%3A1');
    expect(count).toBe(1);

    store.publish({ ...state([mine, other], true), Version: 2 });
    expect(root.querySelector('.jdp-scope')).not.toBeNull();
    const pills = [...root.querySelectorAll('.jdp-scope button')].map(b => [b.textContent, b.getAttribute('aria-pressed')]);
    expect(pills.map(x => x[0])).toEqual(['All (2)', 'Mine (1)', 'Others (1)']);
    root.querySelector<HTMLElement>('.jdp-scope button')?.click(); // All: own requests first
    expect([...root.querySelectorAll('.jdp-card-title')].map(e => e.textContent)).toEqual(['Mine (2012)', 'Theirs (2012)']);
    const admin = home.querySelector<HTMLElement>('.jdp-row-card[data-key="movie:2"] a')?.getAttribute('href') ?? '';
    expect(admin).not.toContain('details');
    expect(count).toBe(2);
  });
});

describe('requested tab and bulk actions', () => {
  it('counts bulk targets across everyone, as the server picks them', async () => {
    const page = await import('../src/page');
    const items = [
      card({ Key: 'movie:10', Title: 'Searching one', Step: 'Searching', Tab: 'Active', Mine: false }),
      card({ Key: 'movie:11', Title: 'Pending one', Step: 'PendingApproval', Tab: 'Requested', Mine: true }),
      card({ Key: 'movie:12', Title: 'Waiting one', Step: 'WaitingForRelease', Tab: 'Waiting' }),
      card({ Key: 'movie:13', Title: 'Gone from Radarr', Step: 'Searching', Tab: 'Requested', Attention: 'NotInArr' }),
      card({ Key: 'movie:15', Title: 'Unmonitored', Step: 'Searching', Tab: 'Requested', Attention: 'NotMonitored' }),
      card({ Key: 'movie:14', Title: 'Never found', Step: 'Searching', Tab: 'Active', Attention: 'NoReleaseFound' }),
    ];
    expect(page.bulkCounts(items, 'Requested')).toEqual({ search: 0, approve: 1, remove: 1 });
    expect(page.removable(items).map(c => c.Key)).toEqual(['movie:13']);
    expect(page.bulkCounts(items, 'Waiting')).toEqual({ search: 1, approve: 0, remove: 0 });
    expect(page.bulkCounts(items, 'Active')).toEqual({ search: 2, approve: 0, remove: 0 });
  });

  it('sorts each tab into its sections', async () => {
    const page = await import('../src/page');
    const keys = (tab: 'Active' | 'Requested' | 'Waiting', list: ReturnType<typeof card>[]): [string | null, string[]][] =>
      page.sections(tab, list).map(([l, g]) => [l, g.map(c => c.Key)]);
    expect(keys('Active', [card({ Key: 'nf', Step: 'Searching', Attention: 'NoReleaseFound' }), card({ Key: 'dl' }), card({ Key: 's', Step: 'Searching' })]))
      .toEqual([[null, ['dl', 's']], ['Not found', ['nf']]]);
    expect(keys('Requested', [card({ Key: 'ns', Step: 'Searching', Attention: 'NotInArr' }), card({ Key: 'p', Step: 'PendingApproval' })]))
      .toEqual([['Needs approval', ['p']], ['Not searching', ['ns']]]);
    const w = (Key: string, o: Partial<ReturnType<typeof card>>): ReturnType<typeof card> => card({ Key, Step: 'WaitingForRelease', Tab: 'Waiting', ...o });
    expect(keys('Waiting', [
      w('hold', { OnHold: true }), w('late', { ExpectedRelease: '2027-06-01T00:00:00Z' }), w('retry', { RetryAt: '2027-01-01T00:00:00Z' }),
      w('soon', { ExpectedRelease: '2027-01-15T00:00:00Z' }), w('none', {}),
    ])).toEqual([['By release date', ['soon', 'late']], ['No release date yet', ['retry', 'none', 'hold']]]);
    // a film with only a cinema date (even an early one) has no release date yet; an estimated date counts as a date
    expect(keys('Waiting', [
      w('hold', { OnHold: true, CinemaRelease: '2026-12-01T00:00:00Z' }), w('cinema', { CinemaRelease: '2026-12-20T00:00:00Z' }),
      w('late', { ExpectedRelease: '2027-06-01T00:00:00Z', ExpectedReleaseKind: 'Digital' }),
      w('est', { ExpectedRelease: '2027-03-01T00:00:00Z', ExpectedReleaseKind: 'Estimated', CinemaRelease: '2026-12-25T00:00:00Z' }),
      w('soon', { ExpectedRelease: '2027-01-15T00:00:00Z', ExpectedReleaseKind: 'Digital' }), w('retry', { RetryAt: '2027-01-01T00:00:00Z' }),
    ])).toEqual([['By release date', ['soon', 'est', 'late']], ['No release date yet', ['retry', 'cinema', 'hold']]]);
  });

  it('home row: films without a digital date come behind every dated title; an estimate counts as a date', async () => {
    const { order } = await import('../src/homerow');
    const w = (Key: string, o: Partial<ReturnType<typeof card>>): ReturnType<typeof card> => card({ Key, Step: 'WaitingForRelease', Tab: 'Waiting', ...o });
    const list = order([
      w('cinema', { CinemaRelease: '2026-12-20T00:00:00Z' }), w('late', { ExpectedRelease: '2027-06-01T00:00:00Z' }),
      w('est', { ExpectedRelease: '2027-03-01T00:00:00Z', ExpectedReleaseKind: 'Estimated', CinemaRelease: '2026-12-25T00:00:00Z' }),
      w('retry', { RetryAt: '2027-01-01T00:00:00Z' }), w('soon', { ExpectedRelease: '2027-01-15T00:00:00Z', ExpectedReleaseKind: 'Digital' }),
    ]);
    expect(list.map(c => c.Key)).toEqual(['soon', 'est', 'late', 'cinema', 'retry']); // undated keep their order, as before
  });
});

describe('admin scope', () => {
  it('starts admins on All with their own requests first; normal users only get their own', async () => {
    const page = await import('../src/page');
    const items = [card({ Key: 'movie:2', Title: 'Theirs', Mine: false }), card({ Key: 'movie:1', Title: 'Mine', Mine: true })];
    const admin = { mine: null as null | 'all' | 'mine' | 'others' };
    expect(page.inScope({ Items: items, IsAdmin: true } as never, admin).map(c => c.Key)).toEqual(['movie:1', 'movie:2']);
    expect(admin.mine).toBe('all');
    const user = { mine: null as null | 'all' | 'mine' | 'others' };
    expect(page.inScope({ Items: items, IsAdmin: false } as never, user).map(c => c.Key)).toEqual(['movie:1']);
  });
});
