// Admin settings: the Libraries section. Screenshots it, prints the mapping rows as shown, then adds a row,
// checks its guessed path and removes it again without saving.
import { login, env, BASE, openSettingsSection } from './lib.mjs';
const e = env();
const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
await page.goto(`${BASE}/web/#/configurationpage?name=${encodeURIComponent('Download Progress')}`);
await openSettingsSection(page, 'placeholders');
const section = page.locator('[data-jdp-config] .jdp-libraries').last();
await section.locator('.jdp-mapping').first().waitFor({ timeout: 30000 });
await page.waitForTimeout(1000);
const rows = () => section.locator('.jdp-mapping').evaluateAll(rs => rs.map(r => [...r.querySelectorAll('select, input')].map(x => x.value)));
const before = await rows();
await section.scrollIntoViewIfNeeded();
await section.screenshot({ path: '/w/test/e2e/out/settings-libraries.png' });
await section.locator('.jdp-add-mapping').click();
const sel = section.locator('.jdp-mapping').last().locator('select');
await sel.nth(0).selectOption('sonarr');
await sel.nth(1).selectOption({ index: 1 });
await sel.nth(3).selectOption('Anime Shows');
const added = (await rows()).at(-1);
await section.locator('.jdp-mapping').last().locator('button').click();
const placeholders = await section.locator('.jdp-placeholder-libs').innerText();
// Save the unchanged rows: the stored mappings must come back exactly as they were.
const stored = () => page.evaluate(() => ApiClient.getJSON(ApiClient.getUrl('DownloadProgress/Admin/Settings')).then(s => s.LibraryMappings));
const storedBefore = await stored();
await section.locator('.jdp-save-mappings').click();
await page.waitForFunction(() => /Saved|fail|need/i.test([...document.querySelectorAll('[data-jdp-config] .jdp-mappings-status')].at(-1)?.textContent || ''), null, { timeout: 15000 });
const status = await section.locator('.jdp-mappings-status').textContent();
const roundTrip = JSON.stringify(await stored()) === JSON.stringify(storedBefore);
console.log(JSON.stringify({ before, added, after: (await rows()).length, placeholders, status, roundTrip }));
await browser.close();
