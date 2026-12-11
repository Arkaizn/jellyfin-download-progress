// Live checks against a moving download (stage with test/e2e/stage_look.py first):
//  1. admin page: the card and its buttons survive progress updates; Pause works from the page
//  2. home row: keeps its scroll position and elements while the bars move
//  3. phone: the drawer has a Downloads link
//  4. anonymous calls are refused
import { login, env, BASE } from './lib.mjs';

const e = env();
const PAGE = '#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page';
const KEY = 'movie:133701';
const fails = [];
const check = (ok, what) => { console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`); if (!ok) fails.push(what); };
const width = el => el.evaluate(n => n.querySelector('.itemProgressBarForeground')?.style.width ?? '');

// 1. admin page
{
  const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS);
  await page.goto(`${BASE}/web/${PAGE}`);
  await page.waitForSelector('.page:not(.hide) .jdp-toolbar');
  await page.click('.page:not(.hide) .jdp-scope button:has-text("Others")');
  await page.click('.page:not(.hide) .jdp-tabs button:has-text("Active")');
  const card = await page.waitForSelector(`.page:not(.hide) .jdp-card[data-key="${KEY}"]`);
  const pause = await card.$('.jdp-action:has-text("Pause")');
  const w0 = await width(card);
  await page.waitForTimeout(4000);
  await page.waitForFunction(([c, w]) => c.querySelector('.itemProgressBarForeground')?.style.width !== w, [card, w0], { timeout: 12000 }).catch(() => {});
  const w1 = await width(card);
  check(await card.evaluate(n => n.isConnected), 'admin card element survives 4 s of updates');
  check(pause && await pause.evaluate(n => n.isConnected), 'Pause button survives updates');
  check(w0 !== w1, `bar moved in place (${w0} -> ${w1})`);
  await pause.click();
  await page.click('.jdp-dialog button:has-text("Yes")');
  const resultSel = `.page:not(.hide) .jdp-card[data-key="${KEY}"] .jdp-result`;
  await page.waitForFunction(sel => /^(Done|Failed)/.test(document.querySelector(sel)?.textContent ?? ''), resultSel, { timeout: 15000 }).catch(() => {});
  const result = await page.textContent(resultSel).catch(() => null);
  check(/^Done/.test(result ?? ''), `Pause from the page: "${result}"`);
  const resume = await page.waitForSelector(`.page:not(.hide) .jdp-card[data-key="${KEY}"] .jdp-action:has-text("Resume")`, { timeout: 15000 }).catch(() => null);
  check(!!resume, 'card switches to Paused with a Resume button');
  if (resume) {
    await resume.click();
    await page.click('.jdp-dialog button:has-text("Yes")');
    await page.waitForSelector(`.page:not(.hide) .jdp-card[data-key="${KEY}"] .jdp-action:has-text("Pause")`, { timeout: 15000 });
  }
  await browser.close();
}

// 2. home row
{
  const { browser, page } = await login(e.JF_USER1, e.JF_USER1_PASS, [], { width: 900, height: 900 });
  const row = await page.waitForSelector('.jdp-home-row', { timeout: 20000 });
  await row.scrollIntoViewIfNeeded();
  const scroller = await row.$('.jdp-row-scroller');
  await scroller.evaluate(n => { n.scrollLeft = 300; });
  const card = await row.$(`.jdp-row-card[data-key="${KEY}"]`);
  const w0 = await width(card);
  await page.waitForFunction(([c, w]) => c.querySelector('.itemProgressBarForeground')?.style.width !== w, [card, w0], { timeout: 12000 }).catch(() => {});
  check(await card.evaluate(n => n.isConnected), 'home row card survives updates');
  check(await scroller.evaluate(n => n.scrollLeft) === 300, 'home row keeps its scroll position');
  const w1 = await width(card);
  check(w0 !== w1, `home row bar moved in place (${w0} -> ${w1})`);
  await browser.close();
}

// 3. phone drawer
{
  const { browser, page } = await login(e.JF_USER1, e.JF_USER1_PASS, [], { width: 390, height: 844 });
  const visibleNav = () => page.evaluate(() => [...document.querySelectorAll('.jdp-nav')].some(n => n.getBoundingClientRect().width > 0));
  const before = await visibleNav();
  const opener = page.locator('header button[aria-label="Open Menu"], .mainDrawerButton:visible').first();
  await opener.click();
  await page.waitForTimeout(1200);
  const after = await visibleNav();
  check(after || before, 'Downloads link in the phone drawer');
  if (after) {
    await page.click('.MuiDrawer-root .jdp-nav');
    await page.waitForSelector('.page:not(.hide) .jdp-toolbar', { timeout: 15000 });
    // a closed MUI drawer stays mounted with visibility: hidden
    await page.waitForTimeout(600);
    const open = await page.evaluate(() => [...document.querySelectorAll('.MuiDrawer-root')].some(d => d.checkVisibility({ visibilityProperty: true, opacityProperty: true })));
    check(!open, 'drawer closes and the Downloads page opens');
  }
  if (!(after || before)) {
    console.log(await page.evaluate(() => [...document.querySelectorAll('nav, .MuiDrawer-root, .mainDrawer')].map(n => `${n.tagName}.${String(n.className).slice(0, 80)}`).join('\n')));
  }
  await browser.close();
}

// 4. anonymous
for (const path of ['/DownloadProgress/Web/Page', '/DownloadProgress/Items', '/DownloadProgress/Count']) {
  const r = await fetch(`${BASE}${path}`);
  check(r.status === 401, `anonymous ${path} -> ${r.status}`);
}

console.log(fails.length ? `${fails.length} failed` : 'all live checks passed');
process.exit(fails.length ? 1 : 0);
