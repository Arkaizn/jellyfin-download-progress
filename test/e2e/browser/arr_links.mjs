// "Open in Radarr/Sonarr" on the admin Downloads page (TEST stack): the card's "…" menu has the entry, and it
// opens the title's page in a new tab at the link address from the settings. Run by test/e2e/arr_links.py,
// which sets those addresses first. Prints JSON; exits 1 on a failed check.
import { login, env, BASE } from './lib.mjs';
const e = env();
const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
const errors = [];
const fails = [];
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) fails.push(what); };
page.on('pageerror', err => errors.push(String(err)));
await page.goto(`${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`);
await page.waitForSelector('.page:not(.hide) .jdp-toolbar', { timeout: 30000 });

async function open(tab, title, entry) {
  await page.click(`.page:not(.hide) .jdp-tabs button:has-text("${tab}")`);
  const card = page.locator('.page:not(.hide) .jdp-card', { hasText: title }).first();
  await card.waitFor({ timeout: 15000 });
  await card.locator('.jdp-more-toggle').click();
  const items = await card.locator('.jdp-more-menu:not([hidden]) .jdp-more-item').allTextContents();
  const [popup] = await Promise.all([page.context().waitForEvent('page', { timeout: 10000 }).catch(() => null),
    card.locator('.jdp-more-item', { hasText: entry }).click()]);
  const url = popup ? popup.url() : null;
  const opener = popup ? await popup.evaluate(() => window.opener === null).catch(() => null) : null;
  await popup?.close();
  await page.keyboard.press('Escape');
  return { items, url, opener };
}

const film = await open('Active', 'Big Buck Bunny', 'Open in Radarr');
check(film.items.includes('Open in Radarr') && film.items.includes('Open Radarr queue'), `film menu: ${film.items.join(', ')}`);
check(film.url === 'http://localhost:18878/movie/10378', `opens the film in Radarr: ${film.url}`);
check(film.opener === true, 'no window.opener in the new tab');
const show = await open('Requested', 'Pioneer One', 'Open in Sonarr');
check(show.url === 'http://localhost:18989/series/pioneer-one', `opens the series in Sonarr: ${show.url}`);
check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
await browser.close();
process.exit(fails.length ? 1 : 0);
