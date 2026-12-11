// Downloads page as alice: the "Get alerts on this device" button, end to end, as a pass/fail check.
// Headless Chromium has no push service, so the browser's PushManager is replaced by a stub that hands out a
// subscription with a real P-256 key and an endpoint on an allowed push host (it never receives anything).
// Checked: the button shows, the service worker registers at the plugin's scope, "on" subscribes on the server,
// "Turn off" unsubscribes there again. Real delivery stays a hand test. Exits 1 on a failed check.
import { login, env, BASE } from './lib.mjs';
const e = env();
const fails = [];
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) fails.push(what); };

// granted when the context is made: headless Chromium reports "denied" for a grant given after the page loaded
const { browser, page } = await login(e.JF_USER1, e.JF_USER1_PASS, [], { permissions: ['notifications'] });
await page.addInitScript(() => {
  let sub = null;
  const b64 = bytes => btoa(String.fromCharCode(...new Uint8Array(bytes))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  PushManager.prototype.getSubscription = async function () { return sub; };
  PushManager.prototype.subscribe = async function (opts) {
    if (!opts?.applicationServerKey || opts.applicationServerKey.byteLength !== 65) throw new Error('no VAPID key');
    const pair = await crypto.subtle.generateKey({ name: 'ECDH', namedCurve: 'P-256' }, true, ['deriveBits']);
    const keys = { p256dh: b64(await crypto.subtle.exportKey('raw', pair.publicKey)), auth: b64(crypto.getRandomValues(new Uint8Array(16))) };
    const endpoint = `https://fcm.googleapis.com/fcm/send/jdp-test-${b64(crypto.getRandomValues(new Uint8Array(12)))}`;
    sub = { endpoint, toJSON: () => ({ endpoint, keys }), unsubscribe: async () => { sub = null; return true; } };
    window.__jdpStub = { subscribed: (window.__jdpStub?.subscribed ?? 0) + 1, endpoint, vapid: opts.applicationServerKey.byteLength };
    return sub;
  };
});
const errors = [];
page.on('pageerror', err => errors.push(String(err)));

const status = endpoint => page.evaluate(async ep => {
  const t = JSON.parse(localStorage.getItem('jellyfin_credentials')).Servers[0].AccessToken;
  const r = await fetch('/DownloadProgress/Push/Status', { method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: `MediaBrowser Token="${t}"` }, body: JSON.stringify({ Endpoint: ep }) });
  return (await r.json()).Subscribed;
}, endpoint);

let endpoint = null;
try {
  await page.goto(`${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`);
  await page.reload(); // a hash change keeps the document: the stub only comes in with a new one
  const btn = page.locator('.page:not(.hide) .jdp-push-toggle');
  await btn.waitFor({ timeout: 30000 });
  await page.waitForFunction(() => !document.querySelector('.page:not(.hide) .jdp-push-toggle')?.disabled, null, { timeout: 15000 });
  check(await btn.isVisible(), 'button visible');
  check((await btn.innerText()).includes('Get alerts on this device'), `button starts off: ${await btn.innerText()}`);

  await btn.click();
  await page.waitForFunction(() => document.querySelector('.page:not(.hide) .jdp-push-toggle')?.innerText.includes('Turn off'), null, { timeout: 30000 }).catch(() => {});
  const stub = await page.evaluate(() => window.__jdpStub ?? null);
  if (!stub) console.log(`     note: ${await page.locator('.page:not(.hide) .jdp-push-note').innerText()} | permission: ${await page.evaluate(() => Notification.permission)} | patched: ${await page.evaluate(() => String(PushManager.prototype.subscribe).includes('VAPID'))}`);
  endpoint = stub?.endpoint ?? null;
  check(stub?.vapid === 65, 'subscribed with the server\'s VAPID key');
  check((await btn.innerText()).includes('Turn off alerts on this device'), `button says on: ${await btn.innerText()}`);
  check((await page.locator('.page:not(.hide) .jdp-push-note').innerText()).includes('also when Jellyfin is closed'), 'note explains it');
  check(endpoint !== null && await status(endpoint) === true, 'server has the subscription');
  const scopes = await page.evaluate(async () => (await navigator.serviceWorker.getRegistrations()).map(r => new URL(r.scope).pathname));
  check(scopes.includes('/DownloadProgress/Web/'), `service worker at the plugin scope: ${scopes.join(', ')}`);

  await page.reload();
  await btn.waitFor({ timeout: 30000 });
  await page.waitForFunction(() => document.querySelector('.page:not(.hide) .jdp-push-toggle')?.innerText.includes('Turn off'), null, { timeout: 15000 }).catch(() => {});
  // the stub forgets its subscription on reload, so the page must ask the browser, find none and show "off"
  check((await btn.innerText()).includes('Get alerts'), 'after a reload without a browser subscription: off');
  check(await status(endpoint) === true, 'server keeps it until the browser turns it off');

  // subscribe again and turn it off through the button
  await btn.click();
  await page.waitForFunction(() => document.querySelector('.page:not(.hide) .jdp-push-toggle')?.innerText.includes('Turn off'), null, { timeout: 30000 });
  const second = (await page.evaluate(() => window.__jdpStub)).endpoint;
  await btn.click();
  await page.waitForFunction(() => document.querySelector('.page:not(.hide) .jdp-push-toggle')?.innerText.includes('Get alerts'), null, { timeout: 30000 }).catch(() => {});
  check((await btn.innerText()).includes('Get alerts on this device'), 'turn off: button back to off');
  check(await status(second) === false, 'turn off: server dropped the subscription');
  check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
} finally {
  // never leave a fake subscription behind: an alert to alice would otherwise go to the push host
  for (const ep of [endpoint, await page.evaluate(() => window.__jdpStub?.endpoint ?? null).catch(() => null)]) {
    if (!ep) continue;
    await page.evaluate(async x => {
      const t = JSON.parse(localStorage.getItem('jellyfin_credentials')).Servers[0].AccessToken;
      await fetch('/DownloadProgress/Push/Unsubscribe', { method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: `MediaBrowser Token="${t}"` }, body: JSON.stringify({ Endpoint: x }) });
    }, ep).catch(() => {});
    console.log(`     cleanup: subscription still on the server: ${await status(ep).catch(() => '?')}`);
  }
  await browser.close();
}
process.exit(fails.length ? 1 : 0);
