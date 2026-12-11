// Settings page as admin with Jellyfin Enhanced installed (scripts/test-extras.sh): the overlap notice and its text.
import { login, env, BASE } from './lib.mjs';
const e = env();
const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
await page.goto(`${BASE}/web/#/configurationpage?name=Download%20Progress`);
const notice = page.locator('.page:not(.hide) .jdp-overlap');
await notice.waitFor({ state: 'attached', timeout: 30000 });
await page.waitForTimeout(2000);
const text = (await notice.innerText()).trim();
console.log(JSON.stringify({ visible: await notice.isVisible(), text }));
if (await notice.isVisible()) await notice.screenshot({ path: '/w/test/e2e/out/je-notice.png' });
await browser.close();
