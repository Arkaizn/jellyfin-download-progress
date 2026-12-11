// Bundles the web client into the plugin's embedded resources.
import { build } from 'esbuild';
import { copyFileSync, mkdirSync } from 'node:fs';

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
console.log('built', out);
