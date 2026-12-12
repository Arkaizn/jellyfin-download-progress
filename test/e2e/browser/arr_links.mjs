// The Radarr/Sonarr and download client buttons on the admin Downloads page (TEST stack): each opens its target in
// a new tab, without an opener, at the link address from the settings; the Radarr button of a running download
// first shows its "Queue" segment. Run by test/e2e/arr_links.py, which sets those addresses first.
// Exits 1 on a failed check.
import { login, env, BASE, clickAt } from './lib.mjs';
const e = env();
const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
const errors = [];
const fails = [];
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) fails.push(what); };
page.on('pageerror', err => errors.push(String(err)));
await page.goto(`${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`);
await page.waitForSelector('.page:not(.hide) .jdp-toolbar', { timeout: 30000 });

async function press(card, selector) {
  await clickAt(page, card.locator(selector));
  await page.waitForTimeout(400);
}

/** Clicks a segment where it is (the pill grows under the pointer) and returns the new tab's address. */
async function open(card, selector) {
  const [popup] = await Promise.all([page.context().waitForEvent('page', { timeout: 10000 }).catch(() => null),
    clickAt(page, card.locator(selector))]);
  const url = popup ? popup.url() : null;
  const opener = popup ? await popup.evaluate(() => window.opener === null).catch(() => null) : null;
  await popup?.close();
  await page.waitForTimeout(300);
  return { url, opener };
}

const film = page.locator('.page:not(.hide) .jdp-card', { hasText: 'Big Buck Bunny' }).first();
await film.waitFor({ timeout: 15000 });
check(await film.locator('.jdp-quick-radarr .jdp-quick-main').getAttribute('aria-label') === 'Open in Radarr', 'Radarr button');
await press(film, '.jdp-quick-radarr .jdp-quick-logo');
check(await film.locator('.jdp-quick-radarr.jdp-quick-open').count() === 1, 'first click shows the Queue segment');
const queue = await open(film, '.jdp-quick-radarr .jdp-quick-extra');
check(queue.url === 'http://localhost:18878/activity/queue', `Queue opens the Radarr queue: ${queue.url}`);
await press(film, '.jdp-quick-radarr .jdp-quick-logo');
const page1 = await open(film, '.jdp-quick-radarr .jdp-quick-logo');
check(page1.url === 'http://localhost:18878/movie/10378', `second click opens the film in Radarr: ${page1.url}`);
check(page1.opener === true, 'no window.opener in the new tab');
const client = await open(film, '.jdp-quick-client .jdp-quick-logo');
check(client.url?.startsWith('http://localhost:18085/'), `client button opens SABnzbd: ${client.url}`);
const logo = await film.locator('.jdp-quick-radarr img').evaluate(i => i.complete && i.naturalWidth > 0);
check(logo, 'Radarr logo loads');

const show = page.locator('.page:not(.hide) .jdp-card', { hasText: 'Pioneer One' }).first();
const sonarr = await open(show, '.jdp-quick-sonarr .jdp-quick-logo');
check(sonarr.url === 'http://localhost:18989/series/pioneer-one', `opens the series in Sonarr: ${sonarr.url}`);
check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
await browser.close();
process.exit(fails.length ? 1 : 0);
