// carol (no access to "Movies"): her "On its way" row and Downloads page show none of those titles. Run by
// test/e2e/library_access.py with the hidden and the shown titles as JSON. Exits 1 on a failed check.
import { login, env, BASE } from './lib.mjs';
const hidden = JSON.parse(process.argv[2]);
const shown = JSON.parse(process.argv[3]);
const own = process.argv[4] ?? ''; // carol's own request in a library she cannot open (decision 45)
const e = env();
const fails = [];
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) fails.push(what); };
const { browser, page } = await login(e.JF_USER3, e.JF_USER3_PASS);
await page.goto(`${BASE}/web/#/home.html`);
await page.waitForTimeout(6000);
const row = await page.locator('.jdp-home-row').first().innerText().catch(() => '');
if (shown.length) check(row.length > 0 && shown.every(t => row.includes(t)), `home row shows the show (${row.replace(/\s+/g, ' ').slice(0, 120)})`);
check(hidden.every(t => !row.includes(t)), 'home row shows no Movies title');
await page.goto(`${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`);
await page.waitForSelector('.page:not(.hide) .jdp-toolbar', { timeout: 30000 });
let text = '';
for (const tab of ['Active', 'Requested', 'Waiting', 'Ready']) {
  await page.click(`.page:not(.hide) .jdp-tabs button:has-text("${tab}")`);
  await page.waitForTimeout(300);
  text += await page.locator('.page:not(.hide)').first().innerText().catch(() => '');
}
// a normal user's Downloads page lists only their own requests (carol has none): it must show no Movies title
check(hidden.every(t => !text.includes(t)), 'Downloads page shows no Movies title');
if (own) {
  await page.goto(`${BASE}/web/#/home.html`);
  await page.waitForTimeout(6000);
  const tile = page.locator('.jdp-home-row .jdp-row-card', { hasText: own }).first();
  check(await tile.count() === 1 && (await tile.innerText()).includes('No access'), `home row: ${own} as "No access"`);
  await page.goto(`${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`);
  await page.waitForSelector('.page:not(.hide) .jdp-toolbar', { timeout: 30000 });
  let card = null;
  for (const tab of ['Active', 'Requested', 'Waiting', 'Ready']) {
    await page.click(`.page:not(.hide) .jdp-tabs button:has-text("${tab}")`);
    await page.waitForTimeout(300);
    const c = page.locator('.page:not(.hide) .jdp-card', { hasText: own }).first();
    if (await c.count()) { card = c; break; }
  }
  check(card !== null, `her card for ${own} is on the page`);
  if (card) {
    check((await card.locator('.jdp-noaccess').textContent()) === "This title goes into a library you don't have access to. Ask the admin for access.", 'note on her card (still on its way)');
    check(await card.locator('a').count() === 0 && await card.locator('.jdp-quick-jf').count() === 0, 'no poster link, no title link, no Jellyfin pill');
    await page.screenshot({ path: '/w/test/e2e/out/no-access-card.png' });
  }
}
await browser.close();
process.exit(fails.length ? 1 : 0);
