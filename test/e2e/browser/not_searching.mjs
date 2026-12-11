// "Not searching" titles as the admin sees them (TEST stack), run by test/e2e/not_searching.py.
//   row-hidden / row-shown TITLE: whether the "On its way" home row shows the title.
//   card TITLE ITEMID: the card's "Open in Jellyfin" link and "Remove request" with its confirmation (accepted).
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
  const link = card.locator('a.jdp-open-item');
  check(await link.count() === 1 && (await link.getAttribute('href')) === `#/details?id=${itemId}`, `Open in Jellyfin links to ${itemId}`);
  const remove = card.locator('button.jdp-action', { hasText: 'Remove request' });
  check(await remove.count() === 1, 'button: Remove request');
  await remove.click();
  const dialog = page.locator('dialog[open]');
  check(await dialog.waitFor({ timeout: 5000 }).then(() => true, () => false), 'confirmation opens');
  check((await dialog.innerText()).includes('Seerr request is deleted'), 'confirmation explains it');
  await page.screenshot({ path: '/w/test/e2e/out/not-searching-confirm.png' });
  await dialog.locator('button.button-submit').click();
  const note = card.locator('.jdp-result');
  check(await note.filter({ hasText: 'Done' }).waitFor({ timeout: 20000 }).then(() => true, () => false), `result: ${await note.innerText().catch(() => '?')}`);
}
check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
await browser.close();
process.exit(fails.length ? 1 : 0);
