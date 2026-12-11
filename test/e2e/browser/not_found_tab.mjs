// The Not found tab as the admin sees it (TEST stack), run by test/e2e/not_found.py while a film is there:
// the tab, the card with "searching for N days", "Search again" and the "…" menu with the waiting choices and
// "Remove request", whose confirmation says no files are deleted (cancelled here). Exits 1 on a failed check.
import { login, env, BASE } from './lib.mjs';
const title = process.argv[2];
const e = env();
const fails = [];
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) fails.push(what); };
const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
const errors = [];
page.on('pageerror', err => errors.push(String(err)));
await page.goto(`${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`);
await page.waitForSelector('.page:not(.hide) .jdp-toolbar', { timeout: 30000 });
const tabs = await page.$$eval('.page:not(.hide) .jdp-tabs button', n => n.map(x => x.textContent.trim()));
check(tabs.some(t => /^Not found \(\d+\)$/.test(t)) && tabs.indexOf(tabs.find(t => t.startsWith('Not found'))) === 2, `tabs: ${tabs.join(' | ')}`);
await page.click('.page:not(.hide) .jdp-tabs button:has-text("Not found")');
const card = page.locator('.page:not(.hide) .jdp-card', { hasText: title }).first();
check(await card.waitFor({ timeout: 15000 }).then(() => true, () => false), `card for ${title} on Not found`);
const text = await card.innerText();
check(/searching for \d+ days/.test(text), 'shows "searching for N days"');
check(await card.locator('button.jdp-action', { hasText: 'Search again' }).count() === 1, 'main button: Search again');
await card.locator('.jdp-more-toggle').click();
const items = await card.locator('.jdp-more-menu:not([hidden]) .jdp-more-item').allTextContents();
check(['Keep waiting 3 months', 'Keep waiting 6 months', 'Keep waiting 1 year', 'Remove request'].every(i => items.includes(i)), `menu: ${items.join(', ')}`);
await card.locator('.jdp-more-item', { hasText: 'Remove request' }).click();
const dialog = page.locator('dialog[open]');
check(await dialog.waitFor({ timeout: 5000 }).then(() => true, () => false), 'confirmation opens');
const ask = await dialog.innerText();
check(ask.includes('No files are deleted') && ask.includes('Seerr request is deleted'), 'confirmation explains it');
await dialog.locator('button.button-cancel').click();
await page.waitForTimeout(800);
check(await page.locator('.page:not(.hide) .jdp-card', { hasText: title }).count() === 1, 'cancel keeps the card');
await page.screenshot({ path: '/w/test/e2e/out/not-found-tab.png' });
check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
await browser.close();
process.exit(fails.length ? 1 : 0);
