// Bundles the web client into the plugin's embedded resources.
import { build } from 'esbuild';
import { copyFileSync, mkdirSync, readdirSync } from 'node:fs';

const out = '../src/Jellyfin.Plugin.DownloadProgress/Web/dist';
mkdirSync(out, { recursive: true });
await build({
  entryPoints: ['src/main.ts'],
  bundle: true,
  format: 'iife',
  target: 'es2019',
  minify: true,
  legalComments: 'none',
  outfile: `${out}/client.js`,
});
copyFileSync('src/client.css', `${out}/client.css`);
copyFileSync('src/sw.js', `${out}/sw.js`);
// logos of Radarr, Sonarr, SABnzbd and qBittorrent for the quick-open pills (flat names: logo-radarr.svg)
for (const f of readdirSync('assets/logos')) if (f.endsWith('.svg')) copyFileSync(`assets/logos/${f}`, `${out}/logo-${f}`);
console.log('built', out);
