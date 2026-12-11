// carol (no access to "Movies"): her "On its way" row and Downloads page show none of those titles. Run by
// test/e2e/library_access.py with the hidden and the shown titles as JSON. Exits 1 on a failed check.
import { login, env, BASE } from './lib.mjs';
const hidden = JSON.parse(process.argv[2]);
const shown = JSON.parse(process.argv[3]);
const e = env();
const fails = [];
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) fails.push(what); };
const { browser, page } = await login(e.JF_USER3, e.JF_USER3_PASS);
await page.goto(`${BASE}/web/#/home.html`);
await page.waitForTimeout(6000);
const row = await page.locator('.jdp-home-row').first().innerText().catch(() => '');
check(row.length > 0 && shown.every(t => row.includes(t)), `home row shows the show (${row.replace(/\s+/g, ' ').slice(0, 120)})`);
check(hidden.every(t => !row.includes(t)), 'home row shows no Movies title');
await page.goto(`${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`);
await page.waitForSelector('.page:not(.hide) .jdp-toolbar', { timeout: 30000 });
let text = '';
for (const tab of ['Active', 'Requested', 'Not found', 'Waiting', 'Ready']) {
  await page.click(`.page:not(.hide) .jdp-tabs button:has-text("${tab}")`);
  await page.waitForTimeout(300);
  text += await page.locator('.page:not(.hide)').first().innerText().catch(() => '');
}
// a normal user's Downloads page lists only their own requests (carol has none): it must show no Movies title
check(hidden.every(t => !text.includes(t)), 'Downloads page shows no Movies title');
await browser.close();
process.exit(fails.length ? 1 : 0);
