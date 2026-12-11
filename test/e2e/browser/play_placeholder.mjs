// Opens a placeholder's detail page as alice, presses Play and checks that the "not ready yet" clip plays.
import { login, env, BASE } from './lib.mjs';
const id = process.argv[2];
const e = env();
const { browser, page } = await login(e.JF_USER1, e.JF_USER1_PASS);
await page.goto(`${BASE}/web/#/details?id=${id}`);
await page.waitForSelector('.detailPagePrimaryContainer, .itemDetailPage:not(.hide)', { timeout: 30000 });
await page.waitForTimeout(1500);
const play = page.locator('.page:not(.hide) .btnPlay:visible, .page:not(.hide) button[data-action="resume"]:visible, .page:not(.hide) button[data-action="play"]:visible').first();
await play.click();
const video = await page.waitForSelector('video', { timeout: 30000 });
await page.waitForFunction(v => v.currentTime > 1, video, { timeout: 30000 }).catch(() => {});
const info = await video.evaluate(v => ({ time: v.currentTime, duration: v.duration, paused: v.paused, error: v.error?.code ?? null }));
console.log(JSON.stringify(info));
await page.screenshot({ path: '/w/test/e2e/out/placeholder-playing.png' });
await browser.close();
