// Admin Downloads page: Requested tab groups, a card's "…" menu and the tab's bulk "…" menu (screenshots only).
import { login, env, BASE } from './lib.mjs';
const e = env();
const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
const errors = [];
page.on('pageerror', err => errors.push(String(err)));
await page.goto(`${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`);
await page.waitForSelector('.page:not(.hide) .jdp-toolbar', { timeout: 30000 });
await page.click('.page:not(.hide) .jdp-tabs button:has-text("Requested")');
await page.click('.page:not(.hide) .jdp-scope button:has-text("Others")').catch(() => {});
await page.waitForTimeout(800);
const groups = await page.$$eval('.page:not(.hide) .jdp-group-title', n => n.map(x => x.textContent));
const cardMore = page.locator('.page:not(.hide) .jdp-card .jdp-more-toggle').first();
if (await cardMore.count()) { await cardMore.click(); await page.waitForTimeout(300); }
await page.screenshot({ path: '/w/test/e2e/out/menu-card.png' });
const cardItems = await page.$$eval('.page:not(.hide) .jdp-card .jdp-more-menu:not([hidden]) .jdp-more-item', n => n.map(x => x.textContent));
await page.keyboard.press('Escape');
await page.mouse.click(5, 5);
const tabMore = page.locator('.page:not(.hide) .jdp-toolbar .jdp-more-toggle');
if (await tabMore.count()) { await tabMore.click(); await page.waitForTimeout(300); }
await page.screenshot({ path: '/w/test/e2e/out/menu-tab.png' });
const tabItems = await page.$$eval('.page:not(.hide) .jdp-toolbar .jdp-more-menu:not([hidden]) .jdp-more-item', n => n.map(x => x.textContent));
console.log(JSON.stringify({ groups, cardItems, tabItems, errors }));
await browser.close();
