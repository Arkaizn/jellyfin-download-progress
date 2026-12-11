// "Open in Radarr/Sonarr" in Jellyfin's own item menu (TEST stack), on a details page and on a poster. Run by
// test/e2e/item_menu.py, which sets the link addresses first. Exits 1 on a failed check.
import { login, env, BASE } from './lib.mjs';
const [film, show, plain] = process.argv.slice(2);
const e = env();
const fails = [];
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) fails.push(what); };

async function details(page, id) {
  await page.goto('about:blank');
  await page.goto(`${BASE}/web/#/details?id=${id}`);
  await page.waitForSelector('.page:not(.hide) .btnMoreCommands', { timeout: 30000 });
  await page.waitForTimeout(1000);
}

async function sheetFor(page, open) {
  await open();
  const sheet = page.locator('.actionSheet').last();
  await sheet.waitFor({ timeout: 10000 });
  await page.waitForTimeout(1500);
  return { sheet, items: await sheet.locator('.actionSheetItemText').allTextContents() };
}

const admin = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
let page = admin.page;
const errors = [];
page.on('pageerror', err => errors.push(String(err)));
await details(page, film);
let { sheet, items } = await sheetFor(page, () => page.click('.page:not(.hide) .btnMoreCommands'));
check(items.includes('Open in Radarr') && items.includes('Radarr activity'), `film details menu: …${items.slice(-3).join(', ')}`);
const [popup] = await Promise.all([page.context().waitForEvent('page', { timeout: 10000 }).catch(() => null), sheet.locator('.jdp-arr-entry', { hasText: 'Open in Radarr' }).click()]);
check(popup?.url() === 'http://localhost:18878/movie/133701', `opens the film in Radarr: ${popup?.url()}`);
await popup?.close();
check(await page.locator('.actionSheet').waitFor({ state: 'detached', timeout: 5000 }).then(() => true, () => false), 'the menu closes');

await details(page, show);
({ sheet, items } = await sheetFor(page, () => page.click('.page:not(.hide) .btnMoreCommands')));
check(items.includes('Open in Sonarr'), `series details menu: …${items.slice(-3).join(', ')}`);
await details(page, show);

// a season poster on the series page: its menu leads to the series in Sonarr
const seasonCard = page.locator('.page:not(.hide) .card[data-type="Season"]').first();
if (await seasonCard.count()) {
  ({ sheet, items } = await sheetFor(page, async () => { await seasonCard.hover(); await seasonCard.locator('button[data-action="menu"]').click(); }));
  check(items.includes('Open in Sonarr'), `season poster menu: …${items.slice(-3).join(', ')}`);
} else check(false, 'season poster found');

await details(page, plain);
({ items } = await sheetFor(page, () => page.click('.page:not(.hide) .btnMoreCommands')));
check(!items.some(t => t.startsWith('Open in')), 'no entry for a film Radarr does not have');
check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
await admin.browser.close();

const user = await login(e.JF_USER2, e.JF_USER2_PASS);
page = user.page;
await details(page, film);
({ items } = await sheetFor(page, () => page.click('.page:not(.hide) .btnMoreCommands')));
check(!items.some(t => t.startsWith('Open in')), 'a normal user gets no entry');
await user.browser.close();
process.exit(fails.length ? 1 : 0);
