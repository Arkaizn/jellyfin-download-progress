// Signs in as alice and sits on the home page for N seconds; prints how often the client called the plugin.
import { login, env } from './lib.mjs';
const seconds = Number(process.argv[2] ?? 120);
const e = env();
const { browser, page } = await login(e.JF_USER1, e.JF_USER1_PASS);
const calls = { items: 0, count: 0 };
page.on('request', r => {
  if (r.url().includes('/DownloadProgress/Items')) calls.items++;
  else if (r.url().includes('/DownloadProgress/Count')) calls.count++;
});
const row = await page.$('.jdp-home-row');
if (row) await row.scrollIntoViewIfNeeded();
console.log(`home row ${row ? 'visible' : 'absent'}`);
await page.waitForTimeout(seconds * 1000);
console.log(`client calls in ${seconds} s: ${JSON.stringify(calls)}`);
await browser.close();
