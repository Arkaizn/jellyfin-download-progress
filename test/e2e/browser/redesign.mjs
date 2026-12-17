// Click tests for the 0.4 Downloads page (spec 002), ported from the accepted mockup's click tests. The real
// client runs in the TEST Jellyfin; the card list, the actions, the folder targets and the library scans are
// served from redesign-data.mjs (page.route), so every state is on screen and nothing touches Radarr, Sonarr,
// Seerr or the clients. The real server actions are covered by the Python tests (remove_rules.py, ...).
//   scripts/browser.sh redesign.mjs [skin] [desktop|phone]     skin: default | elegantfin | ultrachromic-light
// Exits 1 on a failed check; screenshots go to test/e2e/out/redesign/.
import { login, env, BASE, SKINS, clickAt } from './lib.mjs';
import { sampleItems } from './redesign-data.mjs';
import { mkdirSync } from 'node:fs';

const skin = process.argv[2] ?? 'default';
const only = process.argv[3] ?? null;
const out = new URL('../out/redesign/', import.meta.url).pathname;
mkdirSync(out, { recursive: true });
const e = env();
const PAGE = `${BASE}/web/#/userpluginsettings.html?pageUrl=/DownloadProgress/Web/Page`;
const fails = [];
let where = '';
const check = (ok, what) => { console.log(`${ok ? 'ok  ' : 'FAIL'} [${where}] ${what}`); if (!ok) fails.push(`[${where}] ${what}`); };

/** Fake server state behind the routes. */
function fakeServer() {
  const s = { items: sampleItems(), version: 1000, actions: [], scans: new Map(), aborted: new Set(), opened: [] };
  s.bump = () => { s.version += 1; };
  s.set = (key, patch) => { const c = s.items.find(x => x.Key === key); Object.assign(c, patch); s.bump(); };
  return s;
}

const LIBS = [['11111111111111111111111111111111', 'Movies'], ['22222222222222222222222222222222', 'Shows']];

async function routes(page, s) {
  await page.route('**/DownloadProgress/Items**', route => route.fulfill({
    contentType: 'application/json',
    headers: { ETag: `W/"${s.version}"` },
    body: JSON.stringify({ Version: s.version, IsAdmin: true, Unavailable: [], CalendarUrl: '#/calendar', RowShowsNotSearched: false, RowHidden: [], Items: s.items }),
  }));
  await page.route('**/DownloadProgress/Count**', route => route.fulfill({ contentType: 'application/json', body: JSON.stringify({ Active: 3, Mine: 1, Version: s.version }) }));
  await page.route('**/DownloadProgress/Admin/Items/Targets**', route => {
    const key = new URL(route.request().url()).searchParams.get('key') ?? '';
    const folders = key.startsWith('season')
      ? [{ Name: 'shows', Path: '/media/shows', Profile: 'HD-1080p', ProfileId: 4, Suggested: !key.startsWith('season:14') },
        { Name: 'anime-shows', Path: '/media/anime-shows', Profile: 'Anime 1080p', ProfileId: 7, Suggested: key.startsWith('season:14') }]
      : [{ Name: 'movies', Path: '/media/movies', Profile: 'HD-1080p', ProfileId: 4, Suggested: true }];
    const profiles = [{ Id: 1, Name: 'Any' }, { Id: 4, Name: 'HD-1080p' }, { Id: 6, Name: 'German 1080p' }, { Id: 7, Name: 'Anime 1080p' }];
    return route.fulfill({ contentType: 'application/json', body: JSON.stringify({ Folders: folders, Profiles: profiles }) });
  });
  await page.route('**/DownloadProgress/Admin/Items/Action', async route => {
    const body = route.request().postDataJSON();
    s.actions.push(body);
    await new Promise(r => setTimeout(r, 600)); // long enough to see the spinner
    const c = s.items.find(x => x.Key === body.Key);
    let res = { Ok: true, Message: 'done' };
    if (body.Action === 'RemoveRequest' && c?.Key === 'season:17:2') res = { Ok: false, Message: "Can't delete, there are already downloaded files." };
    else if (body.Action === 'MarkWaiting') s.set(body.Key, { Tab: 'Waiting', Step: 'WaitingForRelease', OnHold: body.Days === 0, Attention: undefined });
    else if (body.Action === 'Pause') s.set(body.Key, { Step: 'Paused' });
    else if (body.Action === 'Approve') s.set(body.Key, { Tab: 'Active', Step: 'Approved' });
    return route.fulfill({ contentType: 'application/json', body: JSON.stringify(res) });
  });
  const scans = () => LIBS.map(([Id, Name]) => {
    const st = s.scans.get(Id);
    const pct = st ? Math.min(100, (Date.now() - st) / 40) : null; // 4 s per library
    const on = !!st && pct < 100;
    return { Id, Name, Scanning: on, Percent: on ? pct : null, Since: st ? new Date(st).toISOString() : null, CanAbort: on, Aborted: !on && s.aborted.has(Id) };
  });
  await page.route('**/DownloadProgress/Admin/Libraries/Scans', route => route.fulfill({ contentType: 'application/json', body: JSON.stringify(scans()) }));
  await page.route('**/DownloadProgress/Admin/Libraries/Scan', route => {
    const id = route.request().postDataJSON().Id;
    for (const [lid] of LIBS) if (!id || id === lid) { s.scans.set(lid, Date.now()); s.aborted.delete(lid); }
    return route.fulfill({ contentType: 'application/json', body: JSON.stringify(scans()) });
  });
  await page.route('**/DownloadProgress/Admin/Libraries/Scan/Cancel', route => {
    const id = route.request().postDataJSON().Id;
    if (s.scans.delete(id)) s.aborted.add(id);
    return route.fulfill({ contentType: 'application/json', body: JSON.stringify(scans()) });
  });
  // record new tabs instead of opening them (also in the page already loaded: a hash change does not reload it)
  const stub = () => {
    window.__opened = [];
    window.open = (u, t, f) => { window.__opened.push([u, t, f]); return null; };
  };
  await page.addInitScript(stub);
  await page.evaluate(stub);
}

const P = '.page:not(.hide) ';
const cardOf = (page, title) => page.locator(`${P}.jdp-card`, { hasText: title }).first();
const tab = async (page, name) => { await page.click(`${P}.jdp-tabs button:has-text("${name}")`); await page.waitForTimeout(300); };
const buttons = card => card.locator('.jdp-card-actions > button, .jdp-card-actions > a, .jdp-card-actions > .jdp-more > button').evaluateAll(n => n.map(x => x.textContent.trim()));
const opened = page => page.evaluate(() => window.__opened.slice());
const clickPill = async (page, main) => { await clickAt(page, main.locator('.jdp-quick-logo')); await page.waitForTimeout(350); };
const waitVersion = page => page.waitForTimeout(1600); // the page polls every second while something moves

async function desktop() {
  where = `${skin} desktop`;
  const s = fakeServer();
  const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS, SKINS[skin]);
  const errors = [];
  page.on('pageerror', err => errors.push(String(err)));
  await routes(page, s);
  await page.goto(PAGE);
  await page.waitForSelector(`${P}.jdp-card`, { timeout: 30000 });
  await page.waitForTimeout(800);

  // 3: four tabs, also when empty
  const tabs = await page.$$eval(`${P}.jdp-tabs button`, n => n.map(x => x.textContent.trim()));
  check(JSON.stringify(tabs.map(t => t.replace(/ \(\d+\)$/, ''))) === JSON.stringify(['Active', 'Requested', 'Waiting', 'Ready']), `tabs: ${tabs.join(' | ')}`);

  // 1: the chain
  const chains = await page.$$eval(`${P}.jdp-chain`, ols => ols.map(ol => ({
    steps: ol.querySelectorAll('li:not(.jdp-chain-sep):not(.jdp-chain-slide)').length,
    pills: ol.querySelectorAll('.jdp-chain-pill').length,
    seps: ol.querySelectorAll('.jdp-chain-sep').length,
    centred: [...ol.querySelectorAll('.jdp-chain-pill')].every(p => getComputedStyle(p).justifyContent === 'center'),
  })));
  check(chains.length > 0 && chains.every(c => c.steps === 8 && c.pills === 1 && c.seps === 7 && c.centred), `every chain: 8 steps, 7 separators, one centred pill (${chains.length} cards)`);
  const names = await cardOf(page, 'Copper Valley').locator('.jdp-chain li:not(.jdp-chain-sep)').allTextContents();
  check(names.join('|') === 'Requested|Approved|Searching|Downloading|Unpacking|Importing|Adding to Jellyfin|Ready', `chain words: ${names.join(' › ')}`);
  const pill = async title => cardOf(page, title).locator('.jdp-chain-pill').evaluate(p => [p.textContent, [...p.classList].find(c => c.startsWith('jdp-pill-'))]);
  check(JSON.stringify(await pill('Silent Orchard')) === JSON.stringify(['Download failed', 'jdp-pill-problem']), 'download failed: red pill');
  check(JSON.stringify(await pill('Moonfield Station')) === JSON.stringify(['Paused', 'jdp-pill-warn']), 'paused: amber pill');
  check(JSON.stringify(await pill('Paper Planes')) === JSON.stringify(['Adding to Jellyfin', 'jdp-pill-work']), 'adding to Jellyfin: working pill');
  check((await cardOf(page, 'Ember and Ash').innerText()).includes('searching for 2 days'), 'searching title on Active with "searching for N days"');

  // 3: not found section at the bottom of Active
  const groups = await page.$$eval(`${P}.jdp-cards > li`, n => n.map(x => x.classList.contains('jdp-group') ? `#${x.textContent}` : x.querySelector('.jdp-card-title')?.textContent ?? ''));
  check(groups.at(-2) === '#Not found (1)' && groups.at(-1).startsWith('A Map of Small Islands'), `Not found section last: ${groups.slice(-2).join(' / ')}`);
  const nf = cardOf(page, 'A Map of Small Islands');
  check(JSON.stringify(await pill('A Map of Small Islands')) === JSON.stringify(['Not found', 'jdp-pill-warn']), 'not found: amber pill at Searching');
  check(JSON.stringify(await buttons(nf)) === JSON.stringify(['Search again', 'Remove request', 'Keep waiting']), `not found buttons: ${await buttons(nf)}`);

  // 6: healthy running card, problem cards, Scan now
  const light = cardOf(page, 'The Lighthouse Keeper');
  check(JSON.stringify(await buttons(light)) === JSON.stringify(['Pause', '']), `healthy: Pause + "…" (${await buttons(light)})`);
  await light.locator('.jdp-more-toggle').click();
  check(JSON.stringify(await light.locator('.jdp-more-item').allTextContents()) === JSON.stringify(['Blocklist and search', 'Remove download']), '"…" holds Blocklist and Remove');
  await page.keyboard.press('Escape');
  check(await light.locator('.jdp-more-menu').isHidden(), 'Esc closes "…" with the focus on its toggle');
  check((await buttons(cardOf(page, 'Silent Orchard')))[0] === 'Retry (blocklist and search)', 'failed: Retry first');
  check((await buttons(cardOf(page, 'Lanterns at Low Tide')))[0] === 'Retry (blocklist and search)', 'stalled: Retry first');
  const glass = await buttons(cardOf(page, 'The Glass Coast'));
  check(glass[0] === 'Open Radarr queue' && glass[1] === 'Retry (blocklist and search)', `import blocked: queue before Retry (${glass})`);
  const scanNow = await page.locator(`${P}.jdp-action`, { hasText: 'Scan now' }).count();
  check(scanNow === 1 && await cardOf(page, 'Paper Planes').locator('.jdp-action', { hasText: 'Scan now' }).count() === 1, 'Scan now only on the "Adding to Jellyfin" card');
  const ember = cardOf(page, 'Ember and Ash');
  check(JSON.stringify(await buttons(ember)) === JSON.stringify(['Search again', 'Put on hold', 'Search again in']), `searching: ${await buttons(ember)}`);

  // 10: risky buttons neutral at rest, coloured on hover; Cancel grey on open; named, coloured confirm
  const remove = cardOf(page, 'Silent Orchard').locator('.jdp-action', { hasText: 'Remove download' });
  const rest = await remove.evaluate(b => getComputedStyle(b).color);
  await remove.hover();
  await page.waitForTimeout(200);
  const hover = await remove.evaluate(b => getComputedStyle(b).color);
  check(rest !== hover, `Remove download changes colour on hover (${rest} → ${hover})`);
  await remove.click();
  const dlg = page.locator('dialog[open]');
  await dlg.waitFor({ timeout: 5000 });
  const cancelBg = await dlg.locator('.button-cancel').evaluate(b => getComputedStyle(b).backgroundColor);
  const yes = dlg.locator('.button-submit');
  check(await yes.textContent() === 'Remove download' && await yes.evaluate(b => b.classList.contains('jdp-yes-danger')), 'confirm button names the risky action, red');
  check(!/0, 164, 220/.test(cancelBg), `Cancel is not blue on open (${cancelBg})`);
  await page.screenshot({ path: `${out}${skin}-confirm.png` });
  await page.keyboard.press('Escape');

  // 5: links. Poster and title only for a real item; Jellyfin pill; Radarr pill with Queue; client; calendar
  const harbour = cardOf(page, 'Harbour Lights');
  check(await harbour.locator('a.jdp-cover-link').getAttribute('href') === '#/details?id=series-harbour', 'season of a show in Jellyfin: poster opens the series');
  check(await harbour.locator('a.jdp-card-title-link').getAttribute('href') === '#/details?id=series-harbour', 'title opens the series');
  check(await light.locator('a.jdp-cover-link, a.jdp-card-title-link, .jdp-quick-jf').count() === 0, 'placeholder only: no links, no Jellyfin pill');
  const slot = light.locator('.jdp-quick-slot.jdp-quick-radarr');
  const w0 = await slot.evaluate(x => x.getBoundingClientRect().width);
  const box = await slot.boundingBox();
  await page.mouse.move(box.x + box.width / 2, box.y - box.height * 0.35); // in the hit area above the icon
  await page.waitForTimeout(450);
  const w1 = await slot.evaluate(x => x.getBoundingClientRect().width);
  check(w1 > w0 + 20, `hover in the hit area grows the pill (${w0.toFixed(0)} → ${w1.toFixed(0)} px)`);
  const pad = await light.locator('.jdp-title-line').evaluate(l => parseFloat(getComputedStyle(l).paddingRight));
  const endW = await light.locator('.jdp-head-end').evaluate(x => x.getBoundingClientRect().width);
  check(pad >= endW, `title line keeps clear of the pills (${pad.toFixed(0)} ≥ ${endW.toFixed(0)} px)`);
  await page.mouse.click(box.x + box.width / 2, box.y - box.height * 0.35);
  await page.waitForTimeout(400);
  check(await light.locator('.jdp-quick-radarr.jdp-quick-open').count() === 1 && (await opened(page)).length === 0, 'first click opens the Queue segment, opens nothing yet');
  await page.screenshot({ path: `${out}${skin}-queue-open.png` });
  const xb = await light.locator('.jdp-quick-radarr .jdp-quick-extra').boundingBox();
  await page.mouse.click(xb.x + xb.width / 2, xb.y + xb.height / 2);
  check(JSON.stringify((await opened(page)).at(-1)) === JSON.stringify(['http://radarr.example/activity/queue', '_blank', 'noopener,noreferrer']), 'Queue opens the Radarr queue in a new tab');
  await clickPill(page, light.locator('.jdp-quick-client .jdp-quick-main'));
  check((await opened(page)).at(-1)?.[0] === 'http://sabnzbd.example/', 'client pill opens SABnzbd');
  await clickPill(page, light.locator('.jdp-quick-radarr .jdp-quick-main'));
  await page.keyboard.press('Escape');
  check(await light.locator('.jdp-quick-open').count() === 0, 'Esc closes an open pill');
  await clickPill(page, harbour.locator('.jdp-quick-jf .jdp-quick-main'));
  await page.waitForTimeout(500);
  check(page.url().includes('#/details?id=series-harbour'), 'Jellyfin pill opens the item');
  await page.goBack();
  await page.waitForSelector(`${P}.jdp-card`, { timeout: 15000 });

  // 4: Waiting sorted by release date, undated below; calendar pill
  await tab(page, 'Waiting');
  const waiting = await page.$$eval(`${P}.jdp-cards > li`, n => n.map(x => x.classList.contains('jdp-group') ? `#${x.textContent.replace(/ \(\d+\)$/, '')}` : x.querySelector('.jdp-card-title')?.textContent.split(' (')[0]));
  check(JSON.stringify(waiting) === JSON.stringify(['#By release date', 'Orchid Station', 'Brass Meridian', 'Starlight Ferry', 'Nightjar Road', '#No release date yet', 'Kites over Kiln', 'Salt and Starlings', 'Harbour Lights']),
    `waiting order: ${waiting.join(', ')}`);
  await clickPill(page, cardOf(page, 'Orchid Station').locator('.jdp-quick-calendar .jdp-quick-main'));
  await page.waitForTimeout(500);
  check(page.url().endsWith('#/calendar'), 'calendar pill opens the calendar page');
  await page.goto(PAGE);
  await page.waitForSelector(`${P}.jdp-card`, { timeout: 15000 });

  // Requested: sections, not searching cases
  await tab(page, 'Requested');
  const req = await page.$$eval(`${P}.jdp-group-title`, n => n.map(x => x.textContent));
  check(JSON.stringify(req) === JSON.stringify(['Needs approval (3)', 'Not searching (4)']), `requested sections: ${req}`);
  check(JSON.stringify(await buttons(cardOf(page, 'The Quiet Engineers'))) === '[]', 'not monitored: no buttons');
  check(JSON.stringify(await pill('The Quiet Engineers')) === JSON.stringify(['In Radarr, not monitored', 'jdp-pill-warn']), 'not monitored: amber "In Radarr, not monitored" at Approved');
  check(JSON.stringify(await buttons(cardOf(page, 'Cedar Street Choir'))) === JSON.stringify(['Add to Radarr', 'Remove request']), 'only in Seerr: Add to Radarr + Remove request');
  check(JSON.stringify(await buttons(cardOf(page, 'Salt Road'))) === JSON.stringify(['Search', 'Remove request']), 'missing: Search + Remove request');

  // 9: spinner, no success text, error kept
  const salt = cardOf(page, 'Salt Road');
  await salt.locator('.jdp-action', { hasText: 'Remove request' }).click();
  const ask = await page.locator('dialog[open] .jdp-dialog-text').textContent();
  check(ask.includes('the Sonarr entry are deleted') && ask.includes('Files are never deleted'), 'remove request confirm says what goes');
  await page.locator('dialog[open] .button-submit').click();
  await page.waitForTimeout(250);
  check(await salt.locator('.jdp-busy .jdp-spin').count() === 1, 'the clicked button shows a spinner');
  check(await salt.locator('.jdp-action[disabled]').count() === 2, 'the card buttons are disabled while it runs');
  await page.waitForTimeout(900);
  check((await salt.locator('.jdp-result.jdp-fail').textContent()) === "Can't delete, there are already downloaded files.", 'the error stays on the card');
  await waitVersion(page);
  check(await salt.locator('.jdp-result.jdp-fail').count() === 1, 'the error is still there after the next update');

  // 8: Approve with two folders; anime suggested
  await cardOf(page, 'Sky Blade Academy').locator('.jdp-action', { hasText: 'Approve' }).click();
  const ap = page.locator('dialog.jdp-approve[open]');
  check(await ap.waitFor({ timeout: 5000 }).then(() => true, () => false), 'two Sonarr folders: folder choice');
  check(await ap.locator('input:checked').getAttribute('value') === '/media/anime-shows', 'anime: anime folder suggested');
  check((await ap.locator('.jdp-approve-name').allTextContents()).includes('anime-shows (suggested)'), 'suggestion marked');
  const profileSel = ap.locator('select.jdp-approve-select');
  check(await profileSel.inputValue() === '7', 'anime folder: anime profile preselected');
  await page.screenshot({ path: `${out}${skin}-approve.png` });
  await profileSel.selectOption('6');
  await ap.locator('input[value="/media/shows"]').check();
  check(await profileSel.inputValue() === '4', 'another folder: the profile follows it again (also after a pick by hand)');
  await profileSel.selectOption('6');
  await ap.locator('.button-submit').click();
  await page.waitForTimeout(900);
  check(JSON.stringify(s.actions.at(-1)) === JSON.stringify({ Key: 'season:14:1', Action: 'Approve', RootFolder: '/media/shows', ProfileId: 6 }), `approve sends folder and profile: ${JSON.stringify(s.actions.at(-1))}`);
  await cardOf(page, 'Winter Atlas').locator('.jdp-action', { hasText: 'Approve' }).click();
  await page.waitForTimeout(400);
  check(await page.locator('dialog.jdp-approve[open]').count() === 0 && await page.locator('dialog[open]').count() === 1, 'one Radarr folder: plain confirm');
  await page.locator('dialog[open] .button-cancel').click();

  // 9: a card that leaves the tab gets a toast
  await tab(page, 'Active');
  await cardOf(page, 'Ember and Ash').locator('.jdp-action', { hasText: 'Put on hold' }).click();
  await page.locator('dialog[open] .button-submit').click();
  const toast = page.locator('.jdp-toast:not([hidden])', { hasText: 'Ember and Ash' });
  check(await toast.waitFor({ timeout: 8000 }).then(() => true, () => false) && (await toast.textContent()) === 'Ember and Ash (2025) moved to Waiting.', `"moved to" toast: ${await page.locator('.jdp-toast').textContent().catch(() => '')}`);
  check(await cardOf(page, 'Ember and Ash').count() === 0, 'the card left Active');

  // 2: slide on a step change (width change in place, a move, a jump back)
  const slides = [];
  await page.exposeFunction('__slide', x => slides.push(x));
  await page.evaluate(() => new MutationObserver(m => m.forEach(r => r.addedNodes.forEach(n => {
    if (n.classList?.contains('jdp-chain-slide')) window.__slide(n.closest('.jdp-card')?.dataset.key);
  }))).observe(document.body, { childList: true, subtree: true }));
  s.set('movie:1', { Step: 'Paused' });
  await waitVersion(page);
  s.set('movie:3', { Step: 'Importing' });
  await waitVersion(page);
  s.set('movie:9', { Step: 'Searching', Stalled: false, Downloads: [] });
  await waitVersion(page);
  check(slides.includes('movie:1'), 'Downloading → Paused slides (width change in place)');
  check(slides.includes('movie:3'), 'Unpacking → Importing slides');
  check(slides.includes('movie:9'), 'Downloading → Searching slides back');

  // library scans
  await page.click(`${P}.jdp-libscan-toggle`);
  await page.locator(`${P}.jdp-libscan-menu .jdp-more-item`, { hasText: 'Movies' }).click();
  await page.waitForTimeout(1800);
  await page.click(`${P}.jdp-libscan-toggle`);
  await page.locator(`${P}.jdp-libscan-menu .jdp-more-item`, { hasText: 'Shows' }).click();
  await page.waitForTimeout(1500);
  const chips = await page.$$eval(`${P}.jdp-libscan-chip`, n => n.map(x => x.textContent));
  check(chips.length === 2 && chips.every(t => /: \d+ % · 0:0\d$/.test(t)), `two scans with percent and time: ${chips.join(' | ')}`);
  await page.screenshot({ path: `${out}${skin}-scans.png` });
  await page.waitForTimeout(4500);
  const done = await page.$$eval(`${P}.jdp-libscan-chip`, n => n.map(x => x.textContent));
  check(done.some(t => /^Movies: done \(0:0\d\)$/.test(t)), `scan ends as done: ${done.join(' | ')}`);
  await page.waitForTimeout(7000);
  check(await page.locator(`${P}.jdp-libscan-chip`).count() === 0, 'done chips go away');

  // abort: a button on the chip of a scan started here, also at phone width
  await page.click(`${P}.jdp-libscan-toggle`);
  await page.locator(`${P}.jdp-libscan-menu .jdp-more-item`, { hasText: 'Movies' }).click();
  await page.waitForTimeout(1200);
  const abort = page.locator(`${P}.jdp-libscan-chip .jdp-libscan-abort`);
  check(await abort.getAttribute('aria-label') === 'Abort scan of Movies', 'abort button on the chip, named after the library');
  const size = page.viewportSize();
  await page.setViewportSize({ width: 390, height: 800 });
  await page.waitForTimeout(300);
  const fit = await page.locator(`${P}.jdp-libscan-chip`).evaluate(el => {
    const c = el.getBoundingClientRect(); const b = el.querySelector('.jdp-libscan-abort').getBoundingClientRect(); const t = el.querySelector('.jdp-libscan-text');
    return { inChip: b.left >= c.left && b.right <= c.right + 1, onScreen: c.right <= window.innerWidth, oneLine: t.getClientRects().length === 1, button: Math.round(b.width) };
  });
  check(fit.inChip && fit.onScreen && fit.oneLine, `390 px: chip and abort button fit (${JSON.stringify(fit)})`);
  await page.screenshot({ path: `${out}${skin}-scan-abort-390.png` });
  await page.setViewportSize(size);
  await abort.click();
  await page.waitForTimeout(500);
  const aborted = await page.$$eval(`${P}.jdp-libscan-chip`, n => n.map(x => x.textContent));
  check(aborted.length === 1 && /^Movies: aborted \(0:0\d\)$/.test(aborted[0]), `aborted chip: ${aborted.join(' | ')}`);
  check(await page.locator(`${P}.jdp-libscan-chip .jdp-libscan-abort`).count() === 0, 'no abort button on the aborted chip');
  await page.screenshot({ path: `${out}${skin}-scan-aborted.png` });
  await page.waitForTimeout(7000);
  check(await page.locator(`${P}.jdp-libscan-chip`).count() === 0, 'the aborted chip goes away like a done one');

  await page.screenshot({ path: `${out}${skin}-active.png`, fullPage: true });
  check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
  await browser.close();
}

async function phone() {
  where = `${skin} phone`;
  const s = fakeServer();
  const { browser, page } = await login(e.JF_ADMIN_USER, e.JF_ADMIN_PASS, SKINS[skin], { width: 390, height: 844, touch: true });
  const errors = [];
  page.on('pageerror', err => errors.push(String(err)));
  await routes(page, s);
  await page.goto(PAGE);
  await page.waitForSelector(`${P}.jdp-card`, { timeout: 30000 });
  await page.waitForTimeout(800);
  const wide = await page.evaluate(() => document.scrollingElement.scrollWidth);
  check(wide <= 390, `no sideways scrolling (${wide} px)`);
  const light = cardOf(page, 'The Lighthouse Keeper');
  check(await light.locator('.jdp-head-end').evaluate(x => getComputedStyle(x).position) === 'static', 'pills in the flow under the title');
  const titleH = await light.locator('.jdp-card-title').evaluate(x => x.getBoundingClientRect().height);
  check(titleH < 60, `title is not squeezed (${titleH.toFixed(0)} px high)`);
  const logo = await light.locator('.jdp-quick-radarr .jdp-quick-logo').boundingBox();
  const tap = async () => { await page.touchscreen.tap(logo.x + logo.width / 2, logo.y + logo.height / 2); await page.waitForTimeout(400); };
  await tap();
  check(await light.locator('.jdp-quick-radarr.jdp-quick-open').count() === 1 && (await opened(page)).length === 0, 'touch: first tap opens the pill');
  await tap();
  check((await opened(page)).at(-1)?.[0] === 'http://radarr.example/movie/1', 'touch: second tap opens Radarr');
  await page.screenshot({ path: `${out}${skin}-phone.png`, fullPage: true });
  check(errors.length === 0, `no page errors ${errors.join(' | ')}`);
  await browser.close();
}

if (!only || only === 'desktop') await desktop();
if (!only || only === 'phone') await phone();
console.log(fails.length ? `\n${fails.length} failed` : '\nall passed');
process.exit(fails.length ? 1 : 0);
