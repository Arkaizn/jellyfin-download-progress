// The client must never turn a string into HTML. This test fails on any HTML-string API in the sources.
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';

const SRC = join(__dirname, '..', 'src');
const BANNED = [/\.innerHTML\b/, /\.outerHTML\b/, /insertAdjacentHTML/, /document\.write/, /createContextualFragment/, /\beval\(/, /new Function\(/, /DOMParser/];

describe('no HTML strings', () => {
  for (const file of readdirSync(SRC).filter(f => f.endsWith('.ts'))) {
    it(file, () => {
      const code = readFileSync(join(SRC, file), 'utf8');
      for (const re of BANNED) expect(code, `${file} uses ${re}`).not.toMatch(re);
    });
  }
});

describe('no borrowed custom-element classes', () => {
  // Jellyfin calls methods (pause, resume, refreshItems) on elements with these classes.
  const RISKY = [/['" ]itemsContainer['" ]/, /['" ]emby-scroller['" ]/, /['" ]scrollSlider['" ]/];
  for (const file of readdirSync(SRC).filter(f => f.endsWith('.ts'))) {
    it(file, () => {
      const code = readFileSync(join(SRC, file), 'utf8');
      for (const re of RISKY) expect(code, `${file} uses ${re}`).not.toMatch(re);
    });
  }
});
