// Home Screen Sections next to our home row (scripts/test-extras.sh, HSS enabled): what the home page shows
// with our client script, and with it blocked. Run: scripts/browser.sh hss_check.mjs
import { login, env, BASE } from './lib.mjs';
const e = env();
async function home(blockOurs) {
  const { browser, page } = await login(e.JF_USER1, e.JF_USER1_PASS);
  if (blockOurs) await page.route('**/DownloadProgress/Web/client.js*', r => r.abort());
  const errors = [];
  page.on('pageerror', err => errors.push(String(err).slice(0, 200)));
  await page.reload();
  await page.waitForTimeout(8000);
  const sections = await page.evaluate(() =>
    [...document.querySelectorAll('.page:not(.hide) .sections > *')].map(n => (n.querySelector('h2')?.textContent ?? n.className).trim().slice(0, 60)));
  await page.screenshot({ path: `/w/test/e2e/out/hss-${blockOurs ? 'without' : 'with'}-ours.png` });
  await browser.close();
  return { sections, errors };
}
console.log(JSON.stringify({ withOurs: await home(false), withoutOurs: await home(true) }, null, 1));
