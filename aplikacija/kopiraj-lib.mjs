// Kopira biblioteke i font u www/lib, jer aplikacija radi bez bundlera.
import { cpSync, mkdirSync, rmSync } from 'node:fs';

const out = 'www/lib/';
const font = 'node_modules/@fontsource-variable/bricolage-grotesque/';
rmSync(out, { recursive: true, force: true });
mkdirSync(out, { recursive: true });
cpSync('node_modules/@capacitor/core/dist/index.js', out + 'capacitor-core.js');
for (const deo of ['latin', 'latin-ext'])
  cpSync(`${font}files/bricolage-grotesque-${deo}-wght-normal.woff2`, `${out}bricolage-${deo}.woff2`);
cpSync(font + 'LICENSE', out + 'bricolage-LICENSE.txt');
