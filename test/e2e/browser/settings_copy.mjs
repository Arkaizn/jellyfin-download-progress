// Admin settings: the copy buttons next to the webhook URLs and the secret (localhost is a secure context, so the
// clipboard API is used); prints the label and the clipboard after each click.
import { login, env, BASE, openSettingsSection } from './lib.mjs';
const e = env();
const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
await page.goto(`${BASE}/web/#/configurationpage?name=${encodeURIComponent('Download Progress')}`);
await openSettingsSection(page, 'webhooks');
await page.context().grantPermissions(['clipboard-read', 'clipboard-write']);
const buttons = page.locator('[data-jdp-config]').last().locator('.jdp-copy-button');
await buttons.first().waitFor({ timeout: 30000 });
const out = [];
for (let i = 0; i < await buttons.count(); i++) {
  await buttons.nth(i).click();
  await page.waitForTimeout(300);
  out.push({ label: await buttons.nth(i).textContent(), clipboard: (await page.evaluate(() => navigator.clipboard.readText())).slice(0, 50) });
}
console.log(JSON.stringify(out));
await browser.close();
