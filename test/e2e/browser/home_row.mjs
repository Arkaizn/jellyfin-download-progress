// The "On its way" row (TEST stack): no scrollbar, Jellyfin's left/right buttons at the top right when the row is
// wider than the screen, and they scroll it. Screenshots at phone and desktop width. Exits 1 on a failed check.
import { login, env, BASE } from './lib.mjs';
const e = env();
const fails = [];
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) fails.push(what); };
for (const [w, tag] of [[420, 'phone'], [1400, 'desktop']]) {
  const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS, [], { width: w, height: 800 });
  const errors = [];
  page.on('pageerror', err => errors.push(String(err)));
  await page.goto(`${BASE}/web/#/home.html`);
  const row = page.locator('.homePage:not(.hide) .jdp-home-row');
  check(await row.waitFor({ timeout: 30000 }).then(() => true, () => false), `${tag}: row shown`);
  await page.waitForTimeout(1500);
  const info = await row.evaluate(r => {
    const s = r.querySelector('.jdp-row-scroller');
    const b = r.querySelector('.jdp-row-buttons');
    return { bar: s.offsetHeight - s.clientHeight, overflow: s.scrollWidth > s.clientWidth + 1, buttons: !!b && !b.hidden, names: [...r.querySelectorAll('.cardText-first')].map(x => x.textContent) };
  });
  check(info.bar === 0, `${tag}: no scrollbar under the row`);
  check(info.buttons === info.overflow, `${tag}: buttons ${info.buttons ? 'shown' : 'hidden'} (row ${info.overflow ? 'wider than' : 'fits'} the screen)`);
  console.log(`   order: ${info.names.join(' | ')}`);
  if (info.buttons) {
    check(await row.locator('button[data-direction="left"]').isDisabled(), `${tag}: left disabled at the start`);
    await row.locator('button[data-direction="right"]').click();
    await page.waitForTimeout(900);
    check(await row.locator('.jdp-row-scroller').evaluate(s => s.scrollLeft > 0), `${tag}: right button scrolls`);
    check(!(await row.locator('button[data-direction="left"]').isDisabled()), `${tag}: left enabled after scrolling`);
  }
  await page.screenshot({ path: `/w/test/e2e/out/home-row-${tag}.png` });
  check(errors.length === 0, `${tag}: no page errors ${errors.join(' | ')}`);
  await browser.close();
}
process.exit(fails.length ? 1 : 0);
