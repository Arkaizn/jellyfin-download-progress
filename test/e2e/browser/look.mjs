// Headless screenshots for the look checkpoint: Downloads page tabs, poster bars, home row, sidebar.
import { login, env, BASE, SKINS } from './lib.mjs';
import { mkdirSync } from 'node:fs';

const out = new URL('../out/look/', import.meta.url).pathname;
mkdirSync(out, { recursive: true });
const tag = process.argv[2] ?? 'default';
const skin = SKINS[tag];
if (!skin) throw new Error(`unknown skin ${tag}`);
const e = env();
const PAGE = '#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page';

async function shots(user, pass, who) {
  const { browser, page } = await login(user, pass, skin);
  const errors = [];
  page.on('pageerror', err => errors.push(String(err)));
  await page.waitForTimeout(3000);
  await page.screenshot({ path: `${out}${tag}-${who}-home.png` });

  await page.evaluate(() => window.scrollBy(0, 300));
  await page.waitForTimeout(1500);
  await page.screenshot({ path: `${out}${tag}-${who}-home-row.png` });

  await page.goto(`${BASE}/web/${PAGE}`);
  await page.waitForSelector('#jdp-downloads-page .jdp-toolbar', { timeout: 20000 });
  await page.waitForTimeout(1500);
  for (const label of ['Active', 'Requested', 'Waiting for release', 'Ready']) {
    await page.click(`.jdp-tabs button:has-text("${label}")`);
    await page.waitForTimeout(500);
    await page.screenshot({ path: `${out}${tag}-${who}-tab-${label.split(' ')[0].toLowerCase()}.png`, fullPage: true });
  }
  if (who === 'admin') {
    await page.click('.jdp-tabs button:has-text("Active")');
    await page.waitForTimeout(400);
    const btn = await page.$('.jdp-action');
    if (btn) {
      await btn.click();
      await page.waitForTimeout(400);
      await page.screenshot({ path: `${out}${tag}-${who}-confirm.png` });
      await page.keyboard.press('Escape');
    }
  }
  await page.waitForTimeout(400);
  // only admins have the Mine / Others switch
  if (await page.$('.jdp-scope')) await page.click('.jdp-scope button:not(.jdp-pill-on)');
  await page.click('.jdp-tabs button:has-text("Active")');
  await page.waitForTimeout(500);
  await page.screenshot({ path: `${out}${tag}-${who}-others-active.png`, fullPage: true });


  await page.goto(`${BASE}/web/#/movies`);
  await page.waitForTimeout(4000);
  await page.screenshot({ path: `${out}${tag}-${who}-movies.png` });
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(`${BASE}/web/#/home`);
  await page.waitForTimeout(3000);
  await page.screenshot({ path: `${out}${tag}-${who}-phone-home.png` });
  await page.goto(`${BASE}/web/${PAGE}`);
  await page.waitForTimeout(3000);
  // Jellyfin keeps earlier instances of a page hidden in the DOM: act on the visible one.
  if (who === 'admin') await page.click('.page:not(.hide) .jdp-scope button:has-text("Others")');
  await page.click('.page:not(.hide) .jdp-tabs button:has-text("Active")');
  await page.waitForTimeout(800);
  await page.screenshot({ path: `${out}${tag}-${who}-phone.png`, fullPage: true });
  await browser.close();
  return errors;
}

const errs = [...await shots(e.JF_ADMIN_USER, e.JF_ADMIN_PASS, 'admin'), ...await shots(e.JF_USER1, e.JF_USER1_PASS, 'alice')];
console.log(errs.length ? `page errors:\n${errs.join('\n')}` : 'no page errors');
