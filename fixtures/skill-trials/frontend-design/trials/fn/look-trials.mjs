// The current look.html on a trial's site (staged copy), at 375, 768 and 1280 in both themes, optionally after a seed
// script. node look-trials.mjs <stage dir with site\> [seed.js]
import { cpSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { open, sleep } from '../../selftest/browser.mjs';

const [dir, seed] = process.argv.slice(2);
cpSync(join(import.meta.dirname, '../../../../../skills/frontend-design/starter/look.html'), join(dir, 'look.html'));
const page = await open(dir);
await page.size(1000, 900);
if (seed) { await page.goto('site/index.html'); await page.eval(readFileSync(seed, 'utf8')); await sleep(800); }
await page.goto('look.html');
for (const theme of ['dark', 'light']) for (const width of [375, 768, 1280]) {
  const r = await page.eval(`look('site/index.html', '${theme}', ${width})`);
  console.log(`${theme} ${width}:`); for (const p of r.problems) console.log('   ' + p.slice(0, 330));
}
await page.close();
