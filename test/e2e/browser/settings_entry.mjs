// The plugin settings in one click (TEST stack): the gear on the Downloads page and the entry in the admin
// dashboard's menu open the settings page for admins; a normal user sees neither. Exits 1 on a failed check.
import { login, env, BASE } from './lib.mjs';
const e = env();
const fails = [];
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) fails.push(what); };
const PAGE = `${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`;
const settingsShown = page => page.waitForSelector('[data-jdp-config] .jdp-nav [data-nav="overview"]', { timeout: 20000 }).then(() => true, () => false);

const admin = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
let page = admin.page;
const errors = [];
page.on('pageerror', err => errors.push(String(err)));
await page.goto(PAGE);
await page.waitForSelector('.page:not(.hide) .jdp-toolbar', { timeout: 30000 });
const gear = page.locator('.page:not(.hide) .jdp-settings-link');
check(await gear.count() === 1, 'admin: gear on the Downloads page');
await gear.click();
check(await settingsShown(page), 'gear opens the settings page');
await page.screenshot({ path: '/w/test/e2e/out/settings-from-gear.png' });

await page.goto(`${BASE}/web/#/dashboard`);
const entry = page.locator('a[href*="configurationpage?name=Download"]').filter({ hasText: 'Download Progress' }).first();
check(await entry.waitFor({ timeout: 20000 }).then(() => true, () => false), 'admin dashboard menu lists Download Progress');
await page.screenshot({ path: '/w/test/e2e/out/dashboard-menu.png' });
await entry.click();
check(await settingsShown(page), 'dashboard entry opens the settings page');
check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
await admin.browser.close();

const user = await login(e.JF_USER1, e.JF_USER1_PASS);
page = user.page;
await page.goto(PAGE);
await page.waitForSelector('.page:not(.hide) .jdp-toolbar', { timeout: 30000 });
check(await page.locator('.jdp-settings-link').count() === 0, 'alice: no gear');
check(await page.locator('a[href*="configurationpage?name=Download"]').count() === 0, 'alice: no settings link anywhere on the page');
await user.browser.close();
process.exit(fails.length ? 1 : 0);
