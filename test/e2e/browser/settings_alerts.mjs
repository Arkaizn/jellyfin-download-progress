// Admin settings: screenshots the alerts section and presses "Send a test alert"; prints the status text.
import { login, env, BASE, openSettingsSection } from './lib.mjs';
const e = env();
const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
await page.goto(`${BASE}/web/#/configurationpage?name=${encodeURIComponent(process.argv[2] || 'Download Progress')}`);
await openSettingsSection(page, 'alerts');
const section = page.locator('[data-jdp-config] .jdp-alerts').last();
await section.waitFor({ timeout: 30000 });
await page.waitForTimeout(1500);
await section.scrollIntoViewIfNeeded();
await section.screenshot({ path: '/w/test/e2e/out/settings-alerts.png' });
await section.locator('.jdp-test-alert').click();
await page.waitForFunction(() => /Sent|failed/.test(document.querySelector('[data-jdp-config] .jdp-alerts-status')?.textContent || ''), null, { timeout: 15000 });
console.log(JSON.stringify({ status: await section.locator('.jdp-alerts-status').textContent() }));
await browser.close();
