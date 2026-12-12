// "Not found" as the admin sees it (TEST stack), run by test/e2e/not_found.py while a film is in that state: the
// card sits on Active in the "Not found" section at the bottom, with the amber "Not found" pill at Searching,
// "searching for N days", Search again, Remove request and "Keep waiting ▾" (3 months / 6 months / 1 year). The
// Remove request confirmation says files are never deleted (cancelled here). Exits 1 on a failed check.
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
const tabs = await page.$$eval('.page:not(.hide) .jdp-tabs button', n => n.map(x => x.textContent.trim().replace(/ \(\d+\)$/, '')));
check(tabs.join('|') === 'Active|Requested|Waiting|Ready', `tabs: ${tabs.join(' | ')}`);
const card = page.locator('.page:not(.hide) .jdp-card', { hasText: title }).first();
check(await card.waitFor({ timeout: 15000 }).then(() => true, () => false), `card for ${title} on Active`);
const order = await page.$$eval('.page:not(.hide) .jdp-cards > li', n => n.map(x => x.classList.contains('jdp-group') ? `#${x.textContent}` : x.querySelector('.jdp-card-title')?.textContent ?? ''));
const at = order.findIndex(x => x.startsWith('#Not found'));
check(at >= 0 && order.slice(at + 1).some(x => x.startsWith(title)) && !order.slice(at + 1).some(x => x.startsWith('#')), `in the Not found section at the bottom: ${order.join(' / ')}`);
const pill = await card.locator('.jdp-chain-pill').evaluate(p => [p.textContent, p.classList.contains('jdp-pill-warn'), p.previousElementSibling?.previousElementSibling?.textContent]);
check(pill[0] === 'Not found' && pill[1] && pill[2] === 'Approved', `amber "Not found" pill at Searching: ${pill}`);
const text = await card.innerText();
check(/searching for \d+ days/.test(text), 'shows "searching for N days"');
const buttons = await card.locator('.jdp-card-actions > button, .jdp-card-actions > .jdp-more > button').allTextContents();
check(buttons.map(b => b.trim()).join('|') === 'Search again|Remove request|Keep waiting', `buttons: ${buttons.join(', ')}`);
await card.locator('.jdp-drop-toggle').click();
const items = await card.locator('.jdp-more-menu:not([hidden]) .jdp-more-item').allTextContents();
check(items.join('|') === '3 months|6 months|1 year', `Keep waiting: ${items.join(', ')}`);
await page.keyboard.press('Escape');
await card.locator('.jdp-action', { hasText: 'Remove request' }).click();
const dialog = page.locator('dialog[open]');
check(await dialog.waitFor({ timeout: 5000 }).then(() => true, () => false), 'confirmation opens');
const ask = await dialog.innerText();
check(ask.includes('Files are never deleted') && ask.includes('the Radarr entry are deleted'), 'confirmation explains it');
check((await dialog.locator('.button-submit').textContent()) === 'Remove request', 'confirm button names the action');
await dialog.locator('button.button-cancel').click();
await page.waitForTimeout(800);
check(await page.locator('.page:not(.hide) .jdp-card', { hasText: title }).count() === 1, 'cancel keeps the card');
await page.screenshot({ path: '/w/test/e2e/out/not-found-tab.png', fullPage: true });
check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
await browser.close();
process.exit(fails.length ? 1 : 0);
