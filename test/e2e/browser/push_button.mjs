// Downloads page as alice: the "Get alerts on this device" button, the service worker it registers and what
// the browser says. Headless Chromium has no push service, so subscribing may fail here: real delivery is
// checked by hand.
import { login, env, BASE } from './lib.mjs';
const e = env();
// granted when the context is made: headless Chromium reports "denied" for a grant given after the page loaded
const { browser, page } = await login(e.JF_USER1, e.JF_USER1_PASS, [], { permissions: ['notifications'] });
await page.goto(`${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`);
const btn = page.locator('.page:not(.hide) .jdp-push-toggle');
await btn.waitFor({ timeout: 30000 });
await page.waitForTimeout(1000);
await page.locator('.page:not(.hide) .jdp-page').screenshot({ path: '/w/test/e2e/out/push-button.png', clip: undefined }).catch(() => {});
const before = await btn.innerText();
await btn.click();
await page.waitForFunction(() => !document.querySelector('.page:not(.hide) .jdp-push-toggle')?.disabled, null, { timeout: 30000 }).catch(() => {});
await page.waitForTimeout(1000);
const out = await page.evaluate(async () => ({
  note: document.querySelector('.page:not(.hide) .jdp-push-note')?.textContent,
  button: document.querySelector('.page:not(.hide) .jdp-push-toggle')?.innerText,
  scopes: (await navigator.serviceWorker.getRegistrations()).map(r => new URL(r.scope).pathname),
}));
console.log(JSON.stringify({ before, ...out }));
await browser.close();
