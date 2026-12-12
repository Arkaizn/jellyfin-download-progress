// Shared helpers for headless browser checks against the TEST stack (run inside the Playwright container).
import { chromium } from 'playwright';
import { readFileSync } from 'node:fs';

export const BASE = process.env.JDP_JELLYFIN || 'http://localhost:18096';

// The CSS KefinTweaks' Skin Manager links for each skin on a 12.x server (scripts/skinConfig.js).
const KT = 'https://cdn.jsdelivr.net/gh/ranaldsgift/KefinTweaks@latest/';
export const SKINS = {
  default: [],
  elegantfin: [
    'https://cdn.jsdelivr.net/gh/lscambo13/ElegantFin@main/Theme/ElegantFin-jellyfin-theme-build-latest-minified.css',
    `${KT}skins/elegant-kefin.css`, `${KT}skins/fin-kefin-10.11.css`,
    'https://cdn.jsdelivr.net/gh/mihaif7/elegantfin-jf12@main/Theme/ElegantFin-jf12-modern-latest.css',
  ],
  'ultrachromic-light': [
    'https://cdn.jsdelivr.net/gh/CTalvio/Ultrachromic/base.css', 'https://cdn.jsdelivr.net/gh/CTalvio/Ultrachromic/accentlist.css',
    'https://cdn.jsdelivr.net/gh/CTalvio/Ultrachromic/fixes.css', 'https://cdn.jsdelivr.net/gh/CTalvio/Ultrachromic/jf_font.css',
    `${KT}skins/chromic-kefin.css`, 'https://cdn.jsdelivr.net/gh/CTalvio/Ultrachromic/type/light.css',
  ],
};

export function env() {
  const out = {};
  for (const line of readFileSync(new URL('../../stack/.env', import.meta.url), 'utf8').split('\n')) {
    const m = line.match(/^([A-Z0-9_]+)=(.*)$/);
    if (m) out[m[1]] = m[2];
  }
  return out;
}

/** Signs in; `skinCss` lists stylesheets linked into every page load, the way KefinTweaks applies a skin. */
export async function login(user, pass, skinCss = [], { width = 1400, height = 900, har = null, permissions = [], touch = false } = {}) {
  // the headless shell always reports notifications as denied; full Chromium (new headless) honours the grant
  const browser = await chromium.launch(permissions.length ? { channel: 'chromium' } : {});
  const context = await browser.newContext({ viewport: { width, height }, permissions, ...(touch ? { hasTouch: true, isMobile: true } : {}), ...(har ? { recordHar: { path: har, content: 'embed' } } : {}) });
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

/** Clicks the middle of an element by coordinates: the link pills grow under the pointer, so Playwright's own
 * click would wait for them to stand still. */
export async function clickAt(page, locator) {
  const b = await locator.boundingBox();
  await page.mouse.click(b.x + b.width / 2, b.y + b.height / 2);
}
