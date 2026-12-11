// Records a full session as HAR for the secret scan: as admin (plugin settings, test alert, Downloads page,
// home) and as alice (home, Downloads page, a details page). Writes out/har-admin.har and out/har-user.har.
import { login, env, BASE } from './lib.mjs';
const e = env();
const pageUrl = `${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`;

{
  const { browser, page, context } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS, [], { har: '/w/test/e2e/out/har-admin.har' });
  await page.goto(`${BASE}/web/#/configurationpage?name=${encodeURIComponent('Download Progress')}`);
  await page.locator('[data-jdp-config] .jdp-alerts').last().waitFor({ timeout: 30000 });
  await page.waitForTimeout(3000);
  await page.locator('[data-jdp-config] .jdp-test-alert').last().click();
  await page.waitForTimeout(3000);
  await page.goto(pageUrl);
  await page.waitForSelector('.page:not(.hide) .jdp-page .jdp-tabs', { timeout: 30000 });
  await page.waitForTimeout(5000);
  await page.goto(`${BASE}/web/#/home`);
  await page.waitForTimeout(5000);
  await context.close();
  await browser.close();
}
{
  const { browser, page, context } = await login(e.JF_USER1, e.JF_USER1_PASS, [], { har: '/w/test/e2e/out/har-user.har' });
  await page.waitForTimeout(4000);
  await page.goto(pageUrl);
  await page.waitForSelector('.page:not(.hide) .jdp-page .jdp-tabs', { timeout: 30000 });
  await page.waitForTimeout(5000);
  const card = page.locator('.page:not(.hide) .jdp-card a[href*="details"]').first();
  if (await card.count()) { await card.click(); await page.waitForTimeout(4000); }
  await context.close();
  await browser.close();
}
console.log('HAR written');
