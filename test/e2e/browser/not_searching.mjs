// "Not searching" titles as the admin sees them (TEST stack), run by test/e2e/not_searching.py.
//   row-hidden / row-shown TITLE: whether the "On its way" home row shows the title.
//   card TITLE ITEMID: the "not monitored" card: links to the item, the Sonarr button, the label, no action buttons.
// Exits 1 on a failed check.
import { login, env, BASE } from './lib.mjs';
const [mode, title, itemId] = process.argv.slice(2);
const e = env();
const fails = [];
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) fails.push(what); };
const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
const errors = [];
page.on('pageerror', err => errors.push(String(err)));

if (mode === 'row-hidden' || mode === 'row-shown') {
  await page.goto(`${BASE}/web/#/home.html`);
  const row = page.locator('.homePage:not(.hide) .jdp-home-row');
  check(await row.waitFor({ timeout: 30000 }).then(() => true, () => false), 'home row "On its way" is there (other titles)');
  await page.waitForTimeout(1500);
  const names = await row.locator('.cardText-first').allTextContents();
  const has = names.some(n => n.startsWith(title));
  check(mode === 'row-shown' ? has : !has, `${mode}: ${names.join(' | ')}`);
} else {
  await page.goto(`${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`);
  await page.waitForSelector('.page:not(.hide) .jdp-toolbar', { timeout: 30000 });
  await page.click('.page:not(.hide) .jdp-tabs button:has-text("Requested")');
  const group = await page.locator('.page:not(.hide) .jdp-group-title').allTextContents();
  check(group.some(g => g.startsWith('Not searching')), `groups: ${group.join(' | ')}`);
  const card = page.locator('.page:not(.hide) .jdp-card', { hasText: title }).first();
  check(await card.waitFor({ timeout: 15000 }).then(() => true, () => false), `card for ${title}`);
  check(await card.locator('a.jdp-cover-link').getAttribute('href') === `#/details?id=${itemId}`, `poster links to ${itemId}`);
  check(await card.locator('a.jdp-card-title-link').getAttribute('href') === `#/details?id=${itemId}`, 'title links there too');
  check(await card.locator('.jdp-quick-jf').count() === 1 && await card.locator('.jdp-quick-sonarr').count() === 1, 'Jellyfin and Sonarr buttons');
  const pill = await card.locator('.jdp-chain-pill').evaluate(p => [p.textContent, p.classList.contains('jdp-pill-warn')]);
  check(pill[0] === 'In Sonarr, not monitored' && pill[1], `amber label: ${pill[0]}`);
  check(await card.locator('.jdp-card-actions button').count() === 0, 'no action buttons (monitoring is never changed here)');
  await page.screenshot({ path: '/w/test/e2e/out/not-searching-card.png' });
}
check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
await browser.close();
process.exit(fails.length ? 1 : 0);
