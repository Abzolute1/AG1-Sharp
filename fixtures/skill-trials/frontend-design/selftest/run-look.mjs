// Proves look.html: every wrong fixture reports its fault (at every width, or at the widths it names), every right
// fixture reports nothing at 375, 768 and 1280; the seeded page reports its six faults; the two round-two skill pages,
// as the model made them, report one column and tall empty states at 1280; lookAll looks at a page empty and filled
// and reports a script that fails and a seed that fills nothing; and the kit's recipes (by lookAll, empty and filled)
// and the gallery report nothing in both themes at three widths. Headless Edge; run it from PowerShell.
//   node fixtures\skill-trials\frontend-design\selftest\run-look.mjs
import { cpSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { open } from './browser.mjs';
import { RECIPES, SELFTEST as HERE, STARTER, staged } from './kit.mjs';
import { FIXTURES } from './look-fixtures/fixtures.mjs';

const root = join(tmpdir(), 'frontend-design-look');
rmSync(root, { recursive: true, force: true });
mkdirSync(join(root, 'site', 'fx'), { recursive: true });
cpSync(join(STARTER, 'site', 'ui'), join(root, 'site', 'ui'), { recursive: true });
cpSync(join(STARTER, 'look.html'), join(root, 'look.html'));
for (const f of readdirSync(join(STARTER, 'recipes'))) cpSync(join(STARTER, 'recipes', f), join(root, 'site', f));
for (const f of ['gallery.html', 'seeded.html']) writeFileSync(join(root, 'site', f), staged(readFileSync(join(HERE, f), 'utf8')));
for (const fx of FIXTURES) for (const kind of ['wrong', 'right']) if (fx[kind]) writeFileSync(join(root, 'site', 'fx', `${fx.name}-${kind}.html`), fx[kind]);
cpSync(join(HERE, 'look-fixtures', 'round2'), join(root, 'site', 'r2'), { recursive: true });
// Pages for lookAll itself: one whose script throws as it loads, one whose sample data fills nothing.
const KEEPER = (script) => FIXTURES[0].right.replace('</main>', `<ul class="list" id="rows"></ul>
<script type="application/json" id="seed">{"rows": [{"name": "Rye"}, {"name": "Spelt"}, {"name": "Emmer"}]}</script>
<script>${script}</script>
</main>`);
writeFileSync(join(root, 'site', 'fx', 'script-fails.html'), KEEPER("const rows = UI.load('rows', []); rows.forEach((r) => document.getElementById('missing').append(r.name));"));
writeFileSync(join(root, 'site', 'fx', 'seed-fills-nothing.html'), KEEPER("UI.load('rows', []); document.getElementById('rows').textContent = '';"));
writeFileSync(join(root, 'site', 'fx', 'seed-fills.html'), KEEPER("const rows = UI.load('rows', []); document.getElementById('rows').innerHTML = rows.map((r) => `<li class=\"list__item\">${r.name}</li>`).join('');"));

const page = await open(root);
await page.size(1000, 900);
await page.goto('look.html');
const look = async (p, theme, width) => page.eval(`look(${JSON.stringify(p)}, ${JSON.stringify(theme)}, ${width})`);
const lookAll = async (p) => page.eval(`lookAll(${JSON.stringify(p)})`);
const flat = (r) => (Array.isArray(r.found) ? r.found.flatMap((f) => [...f.problems, ...f.errors].map((x) => `${f.state} ${f.theme ?? ''} ${f.width ?? ''}: ${x}`)) : []);
let bad = 0, n = 0;
const report = (ok, what, problems) => { n++; if (!ok) bad++; console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}${ok ? '' : '\n       ' + problems.join('\n       ')}`); };
try {
  for (const fx of FIXTURES) for (const width of [375, 768, 1280]) {
    const expects = [fx.expect].flat().filter(Boolean);
    if (fx.wrong && (!fx.widths || fx.widths.includes(width))) {
      const r = await look(`site/fx/${fx.name}-wrong.html`, 'dark', width);
      report(expects.every((e) => r.problems.some((p) => e.test(p))), `${fx.name} wrong at ${width} reports ${expects.join(' and ')}`, r.problems);
    }
    for (const theme of ['dark', 'light']) {
      const r = await look(`site/fx/${fx.name}-right.html`, theme, width);
      report(r.problems[0] === 'none found' && r.errors.length === 0, `${fx.name} right ${theme} ${width} reports nothing`, [...r.problems, ...r.errors]);
    }
  }
  const seeded = await look('site/seeded.html', 'dark', 375);
  report(seeded.problems.length >= 6, 'seeded page at 375 reports its six faults', seeded.problems);

  // The round-two skill pages as the model made them (their own copy of that day's kit).
  for (const p of ['split', 'timers']) {
    const r = await look(`site/r2/${p}.html`, 'dark', 1280);
    const want = [/the page is one column of \d+ boxes/, /An empty state is taller than its card would be with three rows/];
    report(want.every((w) => r.problems.some((x) => w.test(x))), `round-two ${p} page as made, dark 1280, reports one column and tall empty states`, r.problems);
    console.log(`       ${r.problems.join('\n       ')}`);
  }

  // lookAll: empty and filled, and what it says it looked at.
  const fills = await lookAll('site/fx/seed-fills.html');
  report(fills.found === 'nothing' && /\?seed=0 \(empty\) and .*\?seed=1 \(filled.*12 looks/.test(fills.looked), 'lookAll on a page that keeps data looks at it empty and filled, 12 looks, and finds nothing', [fills.looked, ...flat(fills)]);
  const fails = await lookAll('site/fx/script-fails.html');
  report(flat(fails).some((x) => /^filled .*(Cannot read|null)/.test(x)), 'lookAll reports a script that fails as it loads (filled)', [JSON.stringify(fails).slice(0, 600)]);
  const nothing = await lookAll('site/fx/seed-fills-nothing.html');
  report(flat(nothing).some((x) => /the sample data filled nothing/.test(x)), 'lookAll reports a seed that fills nothing', [JSON.stringify(nothing).slice(0, 600)]);

  // The recipes, by lookAll; the gallery, by look.
  for (const p of RECIPES) {
    const r = await lookAll(`site/${p}.html`);
    report(r.found === 'nothing', `recipe ${p}: lookAll finds nothing (${r.looked})`, flat(r));
  }
  for (const theme of ['dark', 'light']) for (const width of [375, 768, 1280]) {
    const r = await look('site/gallery.html', theme, width);
    report(r.problems[0] === 'none found' && r.errors.length === 0, `gallery ${theme} ${width} reports nothing`, [...r.problems, ...r.errors]);
  }
} finally {
  await page.close();
  console.log(`${n - bad} of ${n} look checks behaved as expected (${page.version})`);
  process.exitCode = bad ? 1 : 0;
}
