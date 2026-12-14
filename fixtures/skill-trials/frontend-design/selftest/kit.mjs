// Where the bundled skill's starter kit is, from this folder (fixtures\skill-trials\frontend-design\selftest), and its recipes.
import { readdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

export const SELFTEST = dirname(fileURLToPath(import.meta.url));
export const STARTER = join(SELFTEST, '..', '..', '..', '..', 'skills', 'frontend-design', 'starter');
export const RECIPES = readdirSync(join(STARTER, 'recipes')).filter((f) => f.endsWith('.html')).map((f) => f.slice(0, -5));
// The maintainers' pages (gallery, icons, seeded) link the kit as ../starter/site/ui/; staged next to the kit's ui/, they link ui/.
export const staged = (html) => html.replaceAll('../starter/site/ui/', 'ui/');
