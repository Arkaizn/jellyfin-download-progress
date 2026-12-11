// Shared helpers for headless browser checks against the TEST stack (run inside the Playwright container).
import { chromium } from 'playwright';
import { readFileSync } from 'node:fs';

export const BASE = process.env.JDP_JELLYFIN || 'http://localhost:18096';

export function env() {
  const out = {};
  for (const line of readFileSync(new URL('../../stack/.env', import.meta.url), 'utf8').split('\n')) {
    const m = line.match(/^([A-Z0-9_]+)=(.*)$/);
    if (m) out[m[1]] = m[2];
  }
  return out;
}

/** Signs in; `skinCss` lists stylesheets linked into every page load, the way KefinTweaks applies a skin. */
export async function login(user, pass, skinCss = [], { width = 1400, height = 900, har = null, permissions = [] } = {}) {
  // the headless shell always reports notifications as denied; full Chromium (new headless) honours the grant
  const browser = await chromium.launch(permissions.length ? { channel: 'chromium' } : {});
  const context = await browser.newContext({ viewport: { width, height }, permissions, ...(har ? { recordHar: { path: har, content: 'embed' } } : {}) });
  const page = await context.newPage();
  if (skinCss.length) {
    await page.addInitScript(urls => {
      const add = () => urls.forEach(u => {
        const l = document.createElement('link');
        l.rel = 'stylesheet';
        l.href = u;
        document.head.append(l);
      });
      if (document.head) add(); else document.addEventListener('DOMContentLoaded', add);
    }, skinCss);
  }
  await page.goto(`${BASE}/web/#/login`);
  await page.waitForSelector('#txtManualName, .manualLoginForm input[type=text], button.btnManual', { timeout: 30000 });
  const manual = await page.$('.btnManual:not(.hide), button[data-action="manuallogin"]');
  if (manual && await manual.isVisible()) await manual.click();
  await page.fill('#txtManualName', user);
  await page.fill('#txtManualPassword', pass);
  await page.click('.manualLoginForm button[type=submit]');
  await page.waitForURL(/#\/home/, { timeout: 30000 });
  await page.waitForSelector('.homePage:not(.hide) .section, .homePage:not(.hide) .verticalSection', { timeout: 30000 }).catch(() => {});
  await page.waitForTimeout(2500);
  return { browser, page, context };
}

// The settings page shows one section at a time: open one by its navigation entry (data-section id).
export async function openSettingsSection(page, id) {
  const nav = page.locator(`[data-jdp-config] [data-nav="${id}"]`).last();
  await nav.waitFor({ timeout: 30000 });
  await nav.click();
}
