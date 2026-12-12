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

describe('live updates', () => {
  it('progress updates keep the same elements, so clicks and focus survive', async () => {
    const store = await import('../src/store');
    const page = await import('../src/page');
    const root = document.createElement('div');
    document.body.append(root);
    page.mount(root);
    const c = card({ Downloads: [{ Client: 'SABnzbd' }] });
    store.publish({ ...state([c], true), Version: 1 });
    const button = root.querySelector<HTMLButtonElement>('.jdp-action')!;
    button.focus();
    const li = root.querySelector('.jdp-card');

    store.publish({ ...state([{ ...c, Progress: 0.8, LeftBytes: 1024 ** 3, EtaSeconds: 60 }], true), Version: 2 });
    expect(root.querySelector('.jdp-card')).toBe(li);
    expect(root.querySelector('.jdp-action')).toBe(button);
    expect(document.activeElement).toBe(button);
    expect(root.querySelector<HTMLElement>('.itemProgressBarForeground')!.style.width).toBe('80%');
    expect(root.querySelector('.jdp-card-note')!.textContent).toBe('1 min left');

    store.publish({ ...state([{ ...c, Step: 'Unpacking', Progress: 1 }], true), Version: 3 });
    expect(root.querySelector('.jdp-card')).not.toBe(li); // a new step redraws the card
    expect(root.querySelector('.jdp-chain-pill')!.textContent).toBe('Unpacking');
    expect(root.querySelector('.jdp-chain-pill')!.getAttribute('aria-current')).toBe('step');
  });
});

describe('home row live updates', () => {
  it('moves bars in place and rebuilds only when a step changes', async () => {
    const store = await import('../src/store');
    const row = await import('../src/homerow');
    const home = document.createElement('div');
    home.className = 'homePage';
    const sections = document.createElement('div');
    sections.className = 'sections';
    home.append(sections);
    document.body.append(home);
    row.start();
    const c = card({ Key: 'movie:9', Progress: 0.1 });
    store.publish({ ...state([c]), Version: 10 });
    const el = document.querySelector('.jdp-row-card');
    expect(el).not.toBeNull();

    store.publish({ ...state([{ ...c, Progress: 0.5 }]), Version: 11 });
    expect(document.querySelector('.jdp-row-card')).toBe(el);
    expect(el!.querySelector<HTMLElement>('.itemProgressBarForeground')!.style.width).toBe('50%');
    expect(el!.querySelector('.jdp-row-step')!.textContent).toBe('Downloading 50 %');

    store.publish({ ...state([{ ...c, Step: 'Importing', Progress: 1 }]), Version: 12 });
    expect(document.querySelector('.jdp-row-card')).not.toBe(el);
  });
});
