// "Alerts on this device": web push opt-in. Browsers only allow the permission prompt after a tap, so nothing
// here runs before the user presses the button. The subscription goes to the plugin, which accepts only known
// push services.
import * as api from './api';
import { h, icon } from './dom';

type State = 'unsupported' | 'insecure' | 'denied' | 'off' | 'on' | 'busy';

function swPath(): string {
  return api.url('DownloadProgress/Web/sw.js');
}

function scope(): string {
  return swPath().replace(/sw\.js$/, '');
}

export function why(): State | null {
  if (!window.isSecureContext) return 'insecure';
  if (!('serviceWorker' in navigator) || !('PushManager' in window) || !('Notification' in window)) return 'unsupported';
  if (Notification.permission === 'denied') return 'denied';
  return null;
}

async function current(): Promise<PushSubscription | null> {
  const reg = await navigator.serviceWorker.getRegistration(scope());
  return (await reg?.pushManager.getSubscription()) ?? null;
}

function b64ToBytes(s: string): Uint8Array<ArrayBuffer> {
  const b = atob(s.replace(/-/g, '+').replace(/_/g, '/') + '='.repeat((4 - (s.length % 4)) % 4));
  return Uint8Array.from(b, c => c.charCodeAt(0));
}

async function state(): Promise<State> {
  const blocked = why();
  if (blocked) return blocked;
  const sub = await current();
  if (!sub) return 'off';
  const r = await api.postJson<{ Subscribed: boolean }>('DownloadProgress/Push/Status', { Endpoint: sub.endpoint });
  return r.data?.Subscribed ? 'on' : 'off';
}

async function enable(): Promise<string | null> {
  if ((await Notification.requestPermission()) !== 'granted') return 'Alerts were not allowed.';
  const reg = await navigator.serviceWorker.register(swPath(), { scope: scope() });
  await navigator.serviceWorker.ready.catch(() => undefined);
  const { PublicKey } = await api.getJson<{ PublicKey: string }>('DownloadProgress/Push/Key');
  let sub = await reg.pushManager.getSubscription();
  try {
    sub ??= await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: b64ToBytes(PublicKey) });
  } catch {
    return 'This browser could not reach its push service. Try again later.';
  }
  const keys = sub.toJSON().keys ?? {};
  const r = await api.postJson<{ errors?: string[] }>('DownloadProgress/Push/Subscribe', { Endpoint: sub.endpoint, P256dh: keys.p256dh, Auth: keys.auth });
  if (!r.ok) {
    await sub.unsubscribe().catch(() => false);
    return r.data?.errors?.[0] ?? 'Alerts could not be turned on.';
  }
  return null;
}

async function disable(): Promise<void> {
  const sub = await current();
  if (!sub) return;
  await api.postJson('DownloadProgress/Push/Unsubscribe', { Endpoint: sub.endpoint });
  await sub.unsubscribe().catch(() => false);
}

const TEXT: Record<State, string> = {
  unsupported: 'This browser cannot get alerts. On an iPhone, add Jellyfin to the Home Screen first and open it from there.',
  insecure: 'Alerts on this device need Jellyfin on HTTPS. You still see messages while Jellyfin is open.',
  denied: 'Alerts are blocked in this browser\'s settings for this site.',
  off: '',
  on: 'This device gets an alert when your titles are ready, also when Jellyfin is closed.',
  busy: '',
};

/** The control; keeps its own state across page redraws. */
export function control(): HTMLElement {
  const box = h('div', { class: 'jdp-push' });
  const note = h('span', { class: 'jdp-push-note fieldDescription', attrs: { role: 'status' } });
  const button = h('button', { class: 'raised emby-button jdp-push-toggle', attrs: { type: 'button', is: 'emby-button' } });
  box.append(button, note);
  let st: State = 'busy';

  const show = (s: State, message?: string): void => {
    st = s;
    button.replaceChildren(icon(s === 'on' ? 'notifications_off' : 'notifications_active'),
      h('span', { text: s === 'on' ? ' Turn off alerts on this device' : ' Get alerts on this device' }));
    button.hidden = s === 'unsupported' || s === 'insecure' || s === 'denied';
    (button as HTMLButtonElement).disabled = s === 'busy';
    note.textContent = message ?? TEXT[s];
  };

  button.addEventListener('click', () => {
    const was = st;
    show('busy');
    (was === 'on' ? disable().then(() => null) : enable())
      .then(err => state().then(s => show(s, err ?? undefined)))
      .catch(() => state().then(s => show(s, 'Something went wrong. Try again.'), () => show('off')));
  });

  show('busy');
  state().then(s => show(s), () => show('off'));
  return box;
}
