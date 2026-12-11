// Settings page (TEST stack): navigation and overview, a section's Save keeps every other setting, the
// home row's hidden states round-trip and the row leaves them out. Puts the settings back. Exits 1 on a failed check.
import { login, env, BASE, openSettingsSection } from './lib.mjs';
const e = env();
const fails = [];
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) fails.push(what); };
const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
const errors = [];
page.on('pageerror', err => errors.push(String(err)));
const api = (method, path, body) => page.evaluate(([m, p, b]) => fetch(window.ApiClient.getUrl('DownloadProgress/Admin/' + p), {
  method: m, headers: { Authorization: `MediaBrowser Token="${window.ApiClient.accessToken()}"`, 'Content-Type': 'application/json' }, body: b ? JSON.stringify(b) : undefined,
}).then(r => r.json()), [method, path, body]);
const PAGE = `${BASE}/web/#/configurationpage?name=${encodeURIComponent('Download Progress')}`;
await page.goto(PAGE);
await openSettingsSection(page, 'overview');
const before = await api('GET', 'Settings');
const cfg = page.locator('[data-jdp-config]').last();
await cfg.locator('.jdp-card').first().waitFor({ timeout: 20000 });
check(await cfg.locator('.jdp-card').count() >= 5, 'overview shows its cards');
check(await cfg.locator('.jdp-nav-item').count() >= 7, 'navigation lists the sections');
check(await cfg.locator('.jdp-panel:not([hidden])').count() === 1, 'one section shown at a time');

await openSettingsSection(page, 'downloads');
const box = v => cfg.locator(`[data-setting-list="HiddenRowStates"][value="${v}"]`);
for (const v of ['Ready', 'Waiting']) { if (!(await box(v).isChecked())) await box(v).check({ force: true }); }
await cfg.locator('[data-section="downloads"] button[type="submit"]').click();
await page.waitForFunction(() => /Saved|fail|must/i.test([...document.querySelectorAll('[data-section="downloads"] .jdp-form-actions .jdp-status')].at(-1)?.textContent || ''), null, { timeout: 15000 });
const after = await api('GET', 'Settings');
check(JSON.stringify(after.HiddenRowStates) === '["Ready","Waiting"]', `hidden states saved: ${JSON.stringify(after.HiddenRowStates)}`);
const changed = Object.keys(before).filter(k => k !== 'HiddenRowStates' && JSON.stringify(before[k]) !== JSON.stringify(after[k]));
check(changed.length === 0, `no other setting changed ${changed.join(',')}`);

await page.reload();
await openSettingsSection(page, 'downloads');
await page.waitForTimeout(1500);
check(await box('Ready').isChecked() && await box('Waiting').isChecked() && !(await box('Downloading').isChecked()), 'checkboxes show the saved states after a reload');

await page.goto(`${BASE}/web/#/home.html`);
await page.waitForTimeout(6000);
const states = await page.evaluate(() => [...document.querySelectorAll('.homePage:not(.hide) .jdp-row-step')].map(x => x.textContent));
check(!states.includes('Ready'), `home row leaves out Ready: ${states.join(' | ')}`);

await api('POST', 'Settings', { HiddenRowStates: before.HiddenRowStates });
const restored = await api('GET', 'Settings');
check(JSON.stringify(restored.HiddenRowStates) === JSON.stringify(before.HiddenRowStates), 'settings put back');
check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
await browser.close();
process.exit(fails.length ? 1 : 0);
