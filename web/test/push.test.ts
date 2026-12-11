import { afterEach, describe, expect, it } from 'vitest';
import { control } from '../src/push';

const flush = () => new Promise(r => setTimeout(r, 0));

describe('alerts on this device', () => {
  afterEach(() => { Object.defineProperty(window, 'isSecureContext', { value: true, configurable: true }); });

  it('explains that HTTPS is needed and hides the button without it', async () => {
    Object.defineProperty(window, 'isSecureContext', { value: false, configurable: true });
    const el = control();
    await flush();
    expect(el.querySelector('button')!.hidden).toBe(true);
    expect(el.textContent).toContain('need Jellyfin on HTTPS');
  });

  it('explains how to get alerts on an iPhone when the browser has no push', async () => {
    Object.defineProperty(window, 'isSecureContext', { value: true, configurable: true });
    const el = control(); // jsdom has no service workers, like Safari outside the Home Screen
    await flush();
    expect(el.querySelector('button')!.hidden).toBe(true);
    expect(el.textContent).toContain('add Jellyfin to the Home Screen');
  });
});
