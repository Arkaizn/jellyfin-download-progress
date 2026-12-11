// Signs in as alice (or the admin with a second argument "admin") and sits on the home page for N seconds, recording every Jellyfin in-app message shown
// (dialogs and toasts). Prints one JSON line per new message; screenshots the first one.
import { login, env } from './lib.mjs';
const seconds = Number(process.argv[2] || 120);
const e = env();
const asAdmin = process.argv[3] === 'admin';
const { browser, page } = await login(asAdmin ? e.JF_ADMIN_USER : e.JF_USER1, asAdmin ? e.JF_ADMIN_PASS : e.JF_USER1_PASS);
console.log('READY');
const seen = new Set();
const end = Date.now() + seconds * 1000;
while (Date.now() < end) {
  const texts = await page.evaluate(() =>
    [...document.querySelectorAll('.dialog, .toast, .toastContainer > *')]
      .filter(el => el.checkVisibility())
      .map(el => ({ text: el.innerText.trim(), html: el.innerHTML.includes('<img') || el.innerHTML.includes('<script') })));
  for (const t of texts) {
    if (!t.text || seen.has(t.text)) continue;
    seen.add(t.text);
    console.log(JSON.stringify(t));
    if (seen.size === 1) await page.screenshot({ path: '/w/test/e2e/out/in-app-message.png' });
  }
  await page.waitForTimeout(500);
}
await browser.close();
