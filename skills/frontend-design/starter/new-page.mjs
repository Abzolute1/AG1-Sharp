// Given file: do not change it. Starts a page from the nearest recipe:
//   npm run page -- small-tool                 writes site\index.html from recipes\small-tool.html
//   npm run page -- settings-form account      writes site\account.html
// Recipes: every file in recipes\. It never overwrites a page. Afterwards npm test lists every sentence of the recipe
// still on the page (its sample data included), until each is replaced with the plan's words.
import { existsSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const here = import.meta.dirname;
const recipes = readdirSync(join(here, 'recipes')).filter((f) => f.endsWith('.html')).map((f) => f.slice(0, -5));
const [name, out = 'index'] = process.argv.slice(2);
if (!recipes.includes(name)) {
  console.error(`Name a recipe: npm run page -- <${recipes.join('|')}> [page name, default index]`);
  process.exit(2);
}
const file = join(here, 'site', `${out.replace(/\.html$/i, '')}.html`);
if (existsSync(file)) {
  console.error(`${file} exists already; this command never overwrites a page. Edit it, or give another page name.`);
  process.exit(1);
}
let src = readFileSync(join(here, 'recipes', `${name}.html`), 'utf8');
src = src.replace(/<body([^>]*)>/i, `<body$1>\n  <!-- Started from recipes/${name}.html. Replace every word, item and number with the plan's; remove the sections
       the plan does not need. npm test lists each recipe sentence still here. -->`);
// The recipe links to itself by its own name; the new page has another.
src = src.replaceAll(`href="${name}.html`, `href="${out.replace(/\.html$/i, '')}.html`);
writeFileSync(file, src);

const text = (s) => s.replace(/<[^>]+>/g, ' ').replace(/&[a-z#0-9]+;/gi, ' ').replace(/\s+/g, ' ').trim();
const headings = [...src.matchAll(/<(h1|h2)\b[^>]*>([\s\S]*?)<\/\1>/gi)].map((m) => `${m[1]}: ${text(m[2])}`);
const links = [...new Set([...src.matchAll(/href="([\w-]+\.html)(#[^"]*)?"/g)].map((m) => m[1]))].filter((h) => !existsSync(join(here, 'site', h)));
console.log(`Wrote ${file} from recipes/${name}.html.`);
console.log('Replace, in order (keep, change or remove each section to match PLAN.md):');
for (const h of headings) console.log(`  ${h}`);
console.log(`  the <title>, the brand in the top bar, every text, list item, number and the data in the page's script`);
if (links.length) console.log(`Links to pages that do not exist in site\\ yet (make them or remove the links): ${links.join(', ')}`);
console.log('Then run npm test.');
