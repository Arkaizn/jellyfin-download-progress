// Prints the progress bar width of one card on the Downloads page as JSON lines {t, w} whenever it changes.
import { login, env, BASE } from './lib.mjs';
const [key, seconds = '120'] = process.argv.slice(2);
const e = env();
const { browser, page } = await login(e.JF_USER1, e.JF_USER1_PASS);
await page.goto(`${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page&card=${encodeURIComponent(key)}`);
await page.waitForSelector(`.page:not(.hide) [data-key="${key}"]`, { timeout: 60000 });
console.log('READY');
const end = Date.now() + Number(seconds) * 1000;
let last = null;
while (Date.now() < end) {
  const w = await page.evaluate(k => {
    const card = [...document.querySelectorAll('.page:not(.hide) [data-key]')].find(x => x.dataset.key === k);
    const fill = card?.querySelector('.jdp-card-body > .jdp-bar .itemProgressBarForeground');
    return fill ? parseFloat(fill.style.width) : null;
  }, key);
  if (w !== null && w !== last) {
    console.log(JSON.stringify({ t: Date.now() / 1000, w }));
    last = w;
  }
  await page.waitForTimeout(50);
}
await browser.close();
