// Kopira biblioteke i fontove u www/lib, jer aplikacija radi bez bundlera.
import { cpSync, mkdirSync, rmSync } from 'node:fs';

const out = 'www/lib/';
rmSync(out, { recursive: true, force: true });
mkdirSync(out, { recursive: true });
cpSync('node_modules/@capacitor/core/dist/index.js', out + 'capacitor-core.js');
for (const [ime, paket] of [
  ['sofia', 'sofia-sans'],
  ['firma', 'sofia-sans-extra-condensed'],
]) {
  const izvor = `node_modules/@fontsource-variable/${paket}`;
  for (const deo of ['latin', 'latin-ext']) cpSync(`${izvor}/files/${paket}-${deo}-wght-normal.woff2`, `${out}${ime}-${deo}.woff2`);
  cpSync(`${izvor}/LICENSE`, `${out}${ime}-LICENSE.txt`);
}
