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
    expect(root.querySelector('.jdp-step')!.textContent).toBe('Unpacking');
  });
});
