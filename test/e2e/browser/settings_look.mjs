// Screenshots of a plugin's settings page as the admin sees it (TEST stack), desktop and phone width.
//   node settings_look.mjs "Download Progress" out-prefix [section]   (section: a data-section id of this plugin's page)
import { login, env, BASE } from './lib.mjs';
const [name = 'Download Progress', prefix = 'settings', section = ''] = process.argv.slice(2);
const e = env();
for (const [w, h, tag] of [[1400, 900, 'desktop'], [420, 900, 'phone']]) {
  const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS, [], { width: w, height: h });
  await page.goto(`${BASE}/web/#/configurationpage?name=${encodeURIComponent(name)}`);
  await page.waitForTimeout(6000);
  if (section) { await page.locator(`[data-jdp-config] [data-nav="${section}"]`).last().click(); await page.waitForTimeout(800); }
  await page.screenshot({ path: `/w/test/e2e/out/${prefix}-${tag}.png`, fullPage: !!section });
  await browser.close();
}
