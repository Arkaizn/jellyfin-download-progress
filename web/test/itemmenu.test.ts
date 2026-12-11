// @vitest-environment jsdom
import { describe, expect, it } from 'vitest';
import { addEntries, itemFor } from '../src/itemmenu';

function el(html: string): HTMLElement {
  const d = document.createElement('div');
  d.innerHTML = html; // test fixture only: Jellyfin's own markup
  document.body.append(d);
  return d;
}

describe("Jellyfin's item menu", () => {
  it('notes the film or series a menu button belongs to', () => {
    const card = el('<div class="card" data-id="41ae6d98d2679df3d2418003271e64e0" data-type="Movie"><button data-action="menu"><span class="x"></span></button></div>');
    expect(itemFor(card.querySelector('.x')!)).toBe('41ae6d98d2679df3d2418003271e64e0');
    const person = el('<div class="card" data-id="aaaabbbbccccddddeeeeffff00001111" data-type="Person"><button data-action="menu"></button></div>');
    expect(itemFor(person.querySelector('button')!)).toBeNull();
    const details = el('<button class="btnMoreCommands"><span class="y"></span></button>');
    expect(itemFor(details.querySelector('.y')!, '#/details?id=5dda624a47d42c202607ae872cc696f0&serverId=x')).toBe('5dda624a47d42c202607ae872cc696f0');
    expect(itemFor(details.querySelector('.y')!, '#/details?id=../evil')).toBeNull();
    expect(itemFor(el('<button class="other"></button>').querySelector('button')!)).toBeNull();
  });

  it('adds "Open in" and the activity page once, only with http(s) links', () => {
    const sheet = el('<div class="actionSheet"><div class="actionSheetScroller"><button class="actionSheetMenuItem" data-id="edit"></button></div></div>').firstElementChild!;
    const links = { App: 'Sonarr', Page: 'http://sonarr:8989/series/pioneer-one', Activity: 'http://sonarr:8989/activity/queue' };
    addEntries(sheet, links);
    addEntries(sheet, links);
    expect(Array.from(sheet.querySelectorAll('.jdp-arr-entry')).map(b => b.textContent)).toEqual(['Open in Sonarr', 'Sonarr activity']);
    const bad = el('<div class="actionSheet"><div class="actionSheetScroller"></div></div>').firstElementChild!;
    addEntries(bad, { ...links, Page: 'javascript:alert(1)' });
    expect(bad.querySelector('.jdp-arr-entry')).toBeNull();
  });
});
