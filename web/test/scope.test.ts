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
    expect(count).toBe(1);

    store.publish({ ...state([mine, other], true), Version: 2 });
    expect(root.querySelector('.jdp-scope')).not.toBeNull();
    expect(count).toBe(2);
  });
});
