import { beforeAll, describe, expect, it, vi } from 'vitest';
import { card, state } from './fixtures';

const EVIL = '<img src=x onerror="window.pwned=1">Evil';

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

function jellyfinCard(id: string): HTMLElement {
  const el = document.createElement('div');
  el.className = 'card';
  el.dataset.id = id;
  const scalable = document.createElement('div');
  scalable.className = 'cardScalable';
  el.append(scalable);
  return el;
}

describe('rendering untrusted text', () => {
  let text = '';

  beforeAll(async () => {
    const store = await import('../src/store');
    const page = await import('../src/page');
    const bars = await import('../src/bars');
    const row = await import('../src/homerow');

    const root = document.createElement('div');
    const home = document.createElement('div');
    home.className = 'homePage';
    const sections = document.createElement('div');
    sections.className = 'sections';
    home.append(sections);
    document.body.append(root, jellyfinCard('11111111222233334444555555555555'), home);

    page.mount(root);
    bars.start();
    row.start();
    const evil = card({ Title: EVIL, AttentionDetail: EVIL, Attention: 'ImportBlocked', Requesters: [EVIL], Downloads: [{ Release: EVIL }] });
    store.publish(state([evil], true));
    text = document.body.textContent ?? '';
  });

  it('shows the title as text on the page, the poster bar and the home row', () => {
    expect(document.querySelector('.jdp-card-title')?.textContent).toContain(EVIL);
    expect(document.querySelector('.jdp-poster')).not.toBeNull();
    expect(document.querySelector('.jdp-home-row .cardText-first')?.textContent).toBe(EVIL);
    expect(text.split(EVIL).length).toBeGreaterThan(3);
  });

  it('never creates elements or runs handlers from that text', () => {
    expect(document.querySelectorAll('img[src="x"]')).toHaveLength(0);
    expect(document.querySelectorAll('[onerror]')).toHaveLength(0);
    expect((window as unknown as { pwned?: number }).pwned).toBeUndefined();
  });

  it('admin details are shown to admins; no "Requested by" or release line any more', () => {
    expect(document.querySelector('.jdp-detail')?.textContent).toBe(EVIL);
    expect(document.querySelector('.jdp-meta')).toBeNull();
  });
});

describe('the dom helper', () => {
  it('refuses event attributes and unsafe links', async () => {
    const { h } = await import('../src/dom');
    expect(() => h('a', { attrs: { onclick: 'x()' } })).toThrow();
    expect(h('a', { attrs: { href: 'javascript:alert(1)' } }).hasAttribute('href')).toBe(false);
    expect(h('img', { attrs: { src: 'https://evil.example/x.png' } }).hasAttribute('src')).toBe(false);
    expect(h('img', { attrs: { src: 'https://image.tmdb.org/t/p/w342/a.jpg' } }).getAttribute('src')).toContain('tmdb');
  });
});
