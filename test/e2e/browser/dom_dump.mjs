// Dumps the parts of the 12.4 web client the plugin's script attaches to.
import { login, env, BASE } from './lib.mjs';
import { writeFileSync, mkdirSync } from 'node:fs';

const e = env();
const { browser, page } = await login(e.JF_USER1, e.JF_USER1_PASS);
const out = {};
out.scripts = await page.$$eval('script[src]', s => s.map(x => x.getAttribute('src')));
out.home = await page.evaluate(() => {
  const sections = [...document.querySelectorAll('.homePage:not(.hide) .section, .homePage:not(.hide) .verticalSection')]
    .slice(0, 8).map(s => ({ cls: s.className, title: s.querySelector('.sectionTitle')?.textContent?.trim() }));
  const card = document.querySelector('.homePage:not(.hide) .card');
  return { sections, cardOuter: card?.outerHTML?.slice(0, 1800), sectionsContainer: document.querySelector('.homePage:not(.hide) .sections')?.className };
});
await page.click('.mainDrawerButton').catch(() => {});
await page.waitForTimeout(1200);
out.drawer = await page.evaluate(() => {
  const d = document.querySelector('.mainDrawer-scrollContainer');
  return d ? d.innerHTML.replace(/\s+/g, ' ').slice(0, 5000) : null;
});
out.appUserMenu = await page.evaluate(() => document.querySelector('#app-user-menu')?.outerHTML?.slice(0, 2000) ?? null);
out.header = await page.evaluate(() => document.querySelector('.skinHeader')?.outerHTML?.replace(/\s+/g, ' ').slice(0, 4000));
await page.goto(`${BASE}/web/#/movies`);
await page.waitForTimeout(4000);
out.moviesUrl = page.url();
out.moviesCard = await page.evaluate(() => document.querySelector('.page:not(.hide) .card')?.outerHTML?.slice(0, 1800));
out.pluginPagesRoute = await page.evaluate(() => typeof window.PluginPages);
mkdirSync(new URL('../out/', import.meta.url), { recursive: true });
writeFileSync(new URL('../out/dom-dump.json', import.meta.url), JSON.stringify(out, null, 1));
await page.screenshot({ path: new URL('../out/home-before.png', import.meta.url).pathname });
await browser.close();
console.log('dumped', Object.keys(out).join(', '));
