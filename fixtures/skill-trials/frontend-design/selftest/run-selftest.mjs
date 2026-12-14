// Proves the kit's checker (skills\frontend-design\starter\test\page.test.mjs): the recipes and the gallery must pass,
// and every check must catch a page seeded with its fault, with the right message. Not shipped with the skill.
//
//   node fixtures\skill-trials\frontend-design\selftest\run-selftest.mjs [--out <folder>] [caseName ...]
//
// Each case gets a workspace under <folder>\<case>\ (default: frontend-design-selftest in the system temporary folder,
// never inside the skill): the starter's package.json, test\ and site\ui\, the case's pages, and output.txt with what
// the checker printed. Exit code 0 when every case behaved as expected. Cases run one after another (light on the CPU).
import { spawnSync } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { SELFTEST as HERE, STARTER, staged } from './kit.mjs';

const args = process.argv.slice(2);
let out = join(tmpdir(), 'frontend-design-selftest');
const only = [];
for (let i = 0; i < args.length; i++) {
  if (args[i] === '--out') out = resolve(args[++i]);
  else only.push(args[i]);
}

const recipes = Object.fromEntries(readdirSync(join(STARTER, 'recipes')).map((f) => [f, readFileSync(join(STARTER, 'recipes', f), 'utf8')]));
const gallery = existsSync(join(HERE, 'gallery.html')) ? staged(readFileSync(join(HERE, 'gallery.html'), 'utf8')) : '';
const tokens = readFileSync(join(STARTER, 'site', 'ui', 'tokens.css'), 'utf8');

// A small valid page; each fault case changes one thing in it.
const PAGE = `<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>Plants · Selftest</title>
  <link rel="stylesheet" href="ui/tokens.css">
  <link rel="stylesheet" href="ui/base.css">
  <script src="ui/ui.js"></script>
  <style>
    .hero { padding-block: var(--space-12); }
    /*STYLE*/
  </style>
</head>
<body>
  <main class="container hero stack">
    <h1>Water the plants</h1>
    <p class="lead">Three plants need water this week.</p>
    <form class="stack" action="done.html">
      <div class="field">
        <label for="plant">Plant</label>
        <input class="input" id="plant" name="plant" aria-describedby="plant-help">
        <p class="field__help" id="plant-help">The name on its pot.</p>
      </div>
      <button class="btn btn--primary" type="submit"><svg class="icon" aria-hidden="true"><use href="#i-check"/></svg>Mark watered</button>
    </form>
    <h2>Next week</h2>
    <p>Nothing is due.</p>
    <!--BODY-->
  </main>
</body>
</html>
`;
// A page that keeps one list with UI.load, and its sample data.
const SEED_OK = '{"plants": [{"name": "Boston fern", "days": 3}, {"name": "Rubber plant", "days": 10}, {"name": "Peace lily", "days": 5}]}';
const SEED_SCRIPT = (json, key) => `<ul class="list" id="plants"></ul>\n<script type="application/json" id="seed">${json}</script>\n<script>const plants = UI.load('${key}', []); document.getElementById('plants').textContent = plants.length;</script>`;
const page = (body = '', style = '') => PAGE.replace('<!--BODY-->', body).replace('/*STYLE*/', style);
const swap = (from, to) => PAGE.replace(from, to);
const site = (index, extra = {}) => ({ 'index.html': index, 'done.html': page().replace('Water the plants', 'Done'), ...extra });

const CASES = [
  // Must pass.
  { name: 'recipes', files: recipes },
  { name: 'gallery', files: { 'gallery.html': gallery } },
  { name: 'base-page', files: site(page()) },
  { name: 'pages-in-other-folder', folder: 'web', files: site(page()) },

  // The folder.
  { name: 'no-pages', files: {}, messages: [/No \.html page in site/] },
  { name: 'missing-folder', folder: 'nowhere', noKit: true, files: {}, messages: [/There is no folder nowhere/] },

  // Page basics.
  { name: 'no-doctype', files: site(swap('<!doctype html>\n', '')), messages: [/start the file with <!doctype html>/] },
  { name: 'no-lang', files: site(swap('<html lang="en">', '<html>')), messages: [/give <html> a language/] },
  { name: 'forced-theme', files: site(swap('<html lang="en">', '<html lang="en" data-theme="dark">')), messages: [/remove data-theme from <html>/] },
  { name: 'no-charset', files: site(swap('<meta charset="utf-8">', '')), messages: [/add <meta charset="utf-8">/] },
  { name: 'no-viewport', files: site(swap('<meta name="viewport" content="width=device-width, initial-scale=1">', '')), messages: [/add <meta name="viewport"/] },
  { name: 'no-zoom', files: site(swap('initial-scale=1"', 'initial-scale=1, user-scalable=no"')), messages: [/must let people zoom/] },
  { name: 'boilerplate-title', files: site(swap('Plants · Selftest', 'Document')), messages: [/give the page a real <title>/] },
  { name: 'no-tokens-link', files: site(swap('<link rel="stylesheet" href="ui/tokens.css">', '')), messages: [/link the tokens in <head>/] },
  { name: 'tokens-after-base', files: site(swap('<link rel="stylesheet" href="ui/tokens.css">\n  <link rel="stylesheet" href="ui/base.css">', '<link rel="stylesheet" href="ui/base.css">\n  <link rel="stylesheet" href="ui/tokens.css">')), messages: [/link ui\/tokens\.css before ui\/base\.css/] },
  { name: 'no-ui-script', files: site(swap('<script src="ui/ui.js"></script>', '')), messages: [/uses the kit's icons or helpers; load them/] },
  { name: 'ui-script-deferred', files: site(swap('<script src="ui/ui.js"></script>', '<script src="ui/ui.js" defer></script>')), messages: [/load ui\/ui\.js without defer/] },

  // Names, labels and focus.
  { name: 'img-no-alt', files: site(page('<img src="ui/tokens.css">')), messages: [/<img src="ui\/tokens\.css">: no alt/] },
  { name: 'svg-not-hidden', files: site(page('<svg class="icon"><use href="#i-check"/></svg>')), messages: [/an inline <svg> needs aria-hidden="true"/] },
  { name: 'unknown-icon', files: site(page('<svg class="icon" aria-hidden="true"><use href="#i-gear"/></svg>')), messages: [/href="#i-gear": there is no such icon\. The kit's icons: .*#i-settings/] },
  { name: 'field-no-label', files: site(swap('<label for="plant">Plant</label>', '')), messages: [/<input id="plant" class="input" name="plant">: this field has no label/] },
  { name: 'label-wrong-for', files: site(swap('<label for="plant">', '<label for="plants">')), messages: [/this field has no label/, /for="plants" points to the id "plants", which is not on the page/] },
  { name: 'icon-button-no-name', files: site(page('<button class="btn btn--icon" type="button"><svg class="icon" aria-hidden="true"><use href="#i-x"/></svg></button>')), messages: [/this button has no name/] },
  { name: 'form-button-no-type', files: site(swap('<button class="btn btn--primary" type="submit">', '<button class="btn btn--primary">')), messages: [/a button in a form needs type="submit" or type="button"/] },
  { name: 'link-no-href', files: site(page('<a class="btn">Open</a>')), messages: [/a link needs href/] },
  { name: 'link-hash', files: site(page('<a href="#">Open</a>')), messages: [/href="#" goes nowhere/] },
  { name: 'link-no-words', files: site(page('<a href="done.html"><svg class="icon" aria-hidden="true"><use href="#i-x"/></svg></a>')), messages: [/this link has no words/] },
  { name: 'duplicate-id', files: site(page('<p id="plant">Again</p>')), messages: [/the id "plant" is used 2 times/] },
  { name: 'describedby-missing', files: site(swap('aria-describedby="plant-help"', 'aria-describedby="plant-hint"')), messages: [/aria-describedby="plant-hint" points to the id "plant-hint"/] },
  { name: 'positive-tabindex', files: site(page('<button class="btn" type="button" tabindex="2">Later</button>')), messages: [/never use a positive tabindex/] },
  { name: 'clickable-div', files: site(page('<div class="card" onclick="go()">Open</div>')), messages: [/a clickable <div> cannot be reached with the keyboard/] },
  { name: 'dialog-no-name', files: site(page('<dialog class="dialog" id="d"><p>Sure?</p></dialog>')), messages: [/give the dialog a name/] },
  { name: 'table-no-header', files: site(page('<table class="table"><tr><td>Fern</td></tr></table>')), messages: [/a table needs a header row of <th> cells/] },

  // Headings.
  { name: 'heading-skip', files: site(page('<h4>Later</h4>')), messages: [/<h4> "Later" follows an <h2>; do not skip a level/] },
  { name: 'two-h1', files: site(page('<h1>Again</h1>')), messages: [/the page has 2 <h1>; it needs exactly one/] },
  { name: 'no-h1', files: site(swap('<h1>Water the plants</h1>', '<h2>Water the plants</h2>')), messages: [/the page has 0 <h1>/] },
  { name: 'empty-heading', files: site(page('<h2></h2>')), messages: [/<h2> is empty/] },

  // Network and local files.
  { name: 'web-font', files: site(swap('<link rel="stylesheet" href="ui/tokens.css">', '<link rel="stylesheet" href="https://fonts.example.org/css?family=Inter">\n  <link rel="stylesheet" href="ui/tokens.css">')), messages: [/href="https:\/\/fonts\.example\.org\/css\?family=Inter" loads from the network/] },
  { name: 'cdn-script', files: site(page('<script src="//cdn.example.org/lib.js"></script>')), messages: [/src="\/\/cdn\.example\.org\/lib\.js" loads from the network/] },
  { name: 'css-import', files: site(page('', '@import url("https://fonts.example.org/inter.css");')), messages: [/<style> loads https:\/\/fonts\.example\.org\/inter\.css from the network/] },
  { name: 'fetch-in-script', files: site(page('<script>fetch("https://api.example.org/plants").then(r => r.json());</script>')), messages: [/https:\/\/api\.example\.org\/plants is fetched from the network/] },
  { name: 'fetch-in-js-file', files: site(page('<script src="app.js"></script>'), { 'app.js': 'import { x } from "https://esm.example.org/x.js";\n' }), messages: [/app\.js: https:\/\/esm\.example\.org\/x\.js is fetched from the network/] },
  { name: 'missing-file', files: site(page('<img src="hero.png" alt="A fern on a sill">')), messages: [/src="hero\.png": the file .*hero\.png does not exist/] },
  { name: 'missing-page-link', files: site(page('<a href="about.html">About</a>')), messages: [/href="about\.html": the file .*about\.html does not exist/] },
  { name: 'missing-anchor', files: site(page('<a href="#faq">Questions</a>')), messages: [/href="#faq" points to an id that is not on the page/] },
  { name: 'preconnect', files: site(swap('<meta charset="utf-8">', '<meta charset="utf-8">\n  <link rel="preconnect" href="https://fonts.example.org">')), messages: [/remove <link rel="preconnect">/] },

  // Tokens only.
  { name: 'raw-hex', files: site(page('', '.x { color: #ff0000; }')), messages: [/color: #ff0000 uses the raw colour #ff0000/] },
  { name: 'raw-rgb-in-css-file', files: site(swap('</head>', '<link rel="stylesheet" href="app.css">\n</head>'), { 'app.css': '.panel {\n  background: rgb(0 0 0 / 0.5);\n}\n' }), messages: [/site\/app\.css:2: background: rgb\(0 0 0 \/ 0\.5\) uses the raw colour rgb\(0 0 0 \/ 0\.5\)/] },
  { name: 'named-colour', files: site(page('', '.x { border: 1px solid white; }')), messages: [/uses the raw colour white/] },
  { name: 'raw-colour-custom-property', files: site(page('', ':root { --brand: hsl(20 80% 50%); }')), messages: [/--brand: hsl\(20 80% 50%\) uses the raw colour/] },
  { name: 'svg-fill', files: site(page('<svg viewBox="0 0 10 10" aria-hidden="true"><circle cx="5" cy="5" r="4" fill="#333"/></svg>')), messages: [/fill="#333" is a raw colour/] },
  { name: 'inline-colour', files: site(page('<p style="color: tomato">Hot</p>')), messages: [/color: tomato uses the raw colour tomato\..*\(in a style attribute\)/] },
  { name: 'font-size-px', files: site(page('', '.x { font-size: 17px; }')), messages: [/font-size: 17px is not on the type scale/] },
  { name: 'font-shorthand', files: site(page('', '.x { font: 600 14px/1.2 sans-serif; }')), messages: [/do not use the font shorthand/] },
  { name: 'font-family', files: site(page('', '.x { font-family: Inter, sans-serif; }')), messages: [/font-family: Inter, sans-serif: use var\(--font\)/] },
  { name: 'spacing-px', files: site(page('', '.x { padding: 10px var(--space-4); }')), messages: [/padding: 10px var\(--space-4\): 10px is not on the spacing scale/] },
  { name: 'spacing-rem', files: site(page('', '.x { margin-top: 1.1rem; }')), messages: [/1\.1rem is not on the spacing scale/] },
  { name: 'gap-px', files: site(page('', '.x { gap: 18px; }')), messages: [/gap: 18px: 18px is not on the spacing scale/] },
  { name: 'radius-px', files: site(page('', '.x { border-radius: 10px; }')), messages: [/border-radius: 10px: use var\(--radius-sm\)/] },
  { name: 'raw-duration', files: site(page('', '.x { transition: opacity 200ms ease; }')), messages: [/200ms is a raw duration/] },
  { name: 'undefined-token', files: site(page('', '.x { gap: var(--space-7); }')), messages: [/var\(--space-7\) is not defined anywhere/] },
  { name: 'too-many-inline-styles', files: site(page(Array.from({ length: 6 }, (_, i) => `<p style="margin-top: var(--space-${i + 1})">Step ${i + 1}</p>`).join('\n'))), messages: [/6 elements have a style attribute; keep it to 5 or fewer/] },
  { name: 'unknown-class', files: site(page('<button class="btn btn-primary" type="button">Go</button>')), messages: [/class "btn-primary" is not defined in any stylesheet \(did you mean "btn--primary"\?\)/] },

  // Content.
  { name: 'lorem', files: site(page('<p>Lorem ipsum dolor sit amet.</p>')), messages: [/"Lorem" is filler/] },
  { name: 'todo', files: site(page('<p>TODO: write the copy</p>')), messages: [/"TODO" is filler/] },

  // Tokens.
  { name: 'token-one-theme', files: site(page()), tokens: tokens.replace(/--text: +light-dark\(#1f1e1c, #eceae4\);/, '--text: #eceae4;'), messages: [/--text has one colour for both themes; write light-dark\(LIGHT, DARK\)/] },
  { name: 'token-three-values', files: site(page()), tokens: tokens.replace('light-dark(#625f57, #a9a69d)', 'light-dark(#625f57, #a9a69d, #000000)'), messages: [/--muted: light-dark\(\) takes exactly two colours/] },
  { name: 'contrast-dark', files: site(page()), tokens: tokens.replace('light-dark(#625f57, #a9a69d)', 'light-dark(#625f57, #5f5d57)'), messages: [/dark theme: --muted on --bg \(text\) has contrast [\d.]+:1; it needs 4\.5:1\. Make --muted lighter/] },
  { name: 'contrast-light-button', files: site(page()), tokens: tokens.replace('light-dark(#b0522d, #d97757)', 'light-dark(#e08a66, #d97757)'), messages: [/light theme: --accent-text on --accent \(primary button\) has contrast/] },
  { name: 'contrast-control-edge', files: site(page()), tokens: tokens.replace('light-dark(#8d897f, #7d7a72)', 'light-dark(#d0ccc2, #7d7a72)'), messages: [/light theme: --border-strong on --surface \(control edge\) has contrast [\d.]+:1; it needs 3:1/] },
  { name: 'unreadable-token', files: site(page()), tokens: tokens.replace('light-dark(#1f1e1c, #eceae4)', 'light-dark(oklch(20% 0 0), #eceae4)'), messages: [/--text: cannot read "oklch\(20% 0 0\)" as a colour/] },
  { name: 'no-theme-override', files: site(page()), tokens: tokens.replace('[data-theme="light"] { color-scheme: light; }', ''), messages: [/keep \[data-theme="light"\] \{ color-scheme: light; \}/] },
  { name: 'recipe-words-replaced', recipes: true, files: site(page()) },
  { name: 'recipe-words-left', recipes: true, files: site(recipes['landing-page.html'].replace('href="landing-page.html"', 'href="index.html"')), messages: [/site\/index\.html still has \d+ sentences of a recipe/, /"Bread baked overnight, ready when you wake up\."/] },
  { name: 'recipe-seed-left', recipes: true, files: site(page(SEED_SCRIPT('{"order": [{"name": "Strong white flour", "kg": 75}, {"name": "Rye flour, coarse", "kg": 25}, {"name": "Spelt", "kg": 5}]}', 'order'))), messages: [/still has \d+ sentences? of a recipe/, /"Strong white flour"/] },

  // Data: kept with UI.load, with sample data for ?seed=1 (look.html looks at the page empty and filled).
  { name: 'seed-wired', files: site(page(SEED_SCRIPT(SEED_OK, 'plants'))) },
  { name: 'local-storage', files: site(page('<script>const plants = JSON.parse(localStorage.getItem("plants") || "[]");</script>')), messages: [/instead of localStorage, so that look\.html can start the page empty \(\?seed=0\) and filled \(\?seed=1\)/, /Load the data with const items = UI\.load\('items', \[\]\)/] },
  { name: 'empty-state-no-data', files: site(page('<ul class="list" id="plants"></ul><div class="empty" id="none" hidden><h3>No plants yet</h3></div><script>document.getElementById("none").hidden = false;</script>')), messages: [/shows an empty state from its script\. Load the data with/] },
  { name: 'seed-missing', files: site(page('<script>const plants = UI.load("plants", []);</script>')), messages: [/loads "plants" with UI\.load but has no sample data for \?seed=1/] },
  { name: 'seed-without-key', files: site(page(SEED_SCRIPT('{"pots": [1, 2, 3]}', 'plants'))), messages: [/the page calls UI\.load\('plants'\), but the seed has no "plants"/] },
  { name: 'seed-too-few', files: site(page(SEED_SCRIPT('{"plants": [{"name": "Fern"}]}', 'plants'))), messages: [/the seed's "plants" has 1 entry; give at least 3/] },
  { name: 'seed-empty-object', files: site(page(SEED_SCRIPT('{"plants": {}}', 'plants'))), messages: [/the seed's "plants" is empty, so \?seed=1 shows the page as empty as \?seed=0/] },
  { name: 'seed-not-json', files: site(page(SEED_SCRIPT("{plants: ['Fern', 'Ivy', 'Palm']}", 'plants'))), messages: [/the seed is not valid JSON/] },
  { name: 'seed-after-script', files: site(page(`<script>const plants = UI.load('plants', []);</script>\n<script type="application/json" id="seed">${SEED_OK}</script>`)), messages: [/put the seed before the script that calls UI\.load/] },
  { name: 'base-css-edited', files: site(page()), base: (b) => b.replace('.muted { color: var(--muted); }', '.muted { color: #888888; }'), messages: [/site\/ui\/base\.css:\d+: color: #888888 uses the raw colour/] },
];

rmSync(out, { recursive: true, force: true });
let failed = 0, ran = 0;
for (const c of CASES) {
  if (only.length && !only.includes(c.name)) continue;
  ran++;
  const dir = join(out, c.name);
  const folder = c.folder || 'site';
  mkdirSync(c.noKit ? dir : join(dir, folder), { recursive: true });
  cpSync(join(STARTER, 'package.json'), join(dir, 'package.json'));
  cpSync(join(STARTER, 'test'), join(dir, 'test'), { recursive: true });
  if (c.recipes) cpSync(join(STARTER, 'recipes'), join(dir, 'recipes'), { recursive: true });
  if (!c.noKit) {
    cpSync(join(STARTER, 'site', 'ui'), join(dir, folder, 'ui'), { recursive: true });
    if (c.tokens) writeFileSync(join(dir, folder, 'ui', 'tokens.css'), c.tokens);
    if (c.base) writeFileSync(join(dir, folder, 'ui', 'base.css'), c.base(readFileSync(join(dir, folder, 'ui', 'base.css'), 'utf8')));
  }
  for (const [name, text] of Object.entries(c.files)) writeFileSync(join(dir, folder, name), text);
  const r = spawnSync(process.execPath, ['--test', '--test-reporter=spec', 'test/page.test.mjs'], { cwd: dir, env: { ...process.env, PAGES: folder, NO_COLOR: '1', FORCE_COLOR: '0' }, encoding: 'utf8' });
  const text = `${r.stdout}\n${r.stderr}`;
  writeFileSync(join(dir, 'output.txt'), text);
  const problems = [];
  if (c.messages) {
    if (r.status === 0) problems.push('expected the checker to fail, but it passed');
    for (const m of c.messages) if (!m.test(text)) problems.push(`missing message ${m}`);
  } else if (r.status !== 0) {
    problems.push(`expected a pass, but the checker failed:\n${text.split('\n').filter((l) => /^\s+(site|web)\/|^\s+(Fix|Every|Use|The|Head|Both|Contrast|Write|There)/.test(l)).slice(0, 30).join('\n')}`);
  }
  if (problems.length) { failed++; console.log(`FAIL ${c.name}\n  ${problems.join('\n  ')}\n  (${join(dir, 'output.txt')})`); }
  else console.log(`ok   ${c.name}`);
}
console.log(`\n${ran - failed} of ${ran} cases behaved as expected${failed ? `; ${failed} did not` : ''}. Workspaces: ${out}`);
process.exit(failed ? 1 : 0);
