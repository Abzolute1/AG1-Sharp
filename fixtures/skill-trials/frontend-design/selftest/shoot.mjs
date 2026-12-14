// Takes pictures of pages with headless Edge over the DevTools protocol, at set widths, in the dark and light system
// theme (prefers-color-scheme is emulated, so the pages' own light-dark() tokens are what switches). For maintainers;
// never shipped to the model. Run it from PowerShell (started from Git Bash, Edge exits at startup on this machine).
//
//   node shoot.mjs --kit --out <folder>                      the kit: gallery, icons, recipes, states, look.html probe
//   node shoot.mjs --site <folder> --out <folder> [--look]    every .html page of a folder (a trial's site\); --look also
//                                                             asks look.html, which must sit next to the folder;
//                                                             --run <file.js> also shoots each page after that script;
//                                                             --seed also shoots each page filled (page.html?seed=1)
//   options: --widths 375,768,1280  --themes dark,light  --scale 1  --only <name prefix,...>
//
// Writes <page>-<width>-<theme>.png (whole page) and shots.json (the browser version, every picture, what each page's
// scripts printed to the console and any errors). Nothing is fetched beyond 127.0.0.1.
import { spawn, spawnSync } from 'node:child_process';
import { createServer } from 'node:http';
import { cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { readFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { basename, dirname, extname, join, resolve, sep } from 'node:path';
import { RECIPES, SELFTEST as HERE, STARTER, staged } from './kit.mjs';

const args = process.argv.slice(2);
const opt = (name, fallback) => { const i = args.indexOf(name); return i >= 0 ? args[i + 1] : fallback; };
const out = resolve(opt('--out', join(tmpdir(), 'frontend-design-shots')));
const widths = opt('--widths', '375,768,1280').split(',').map(Number);
const themes = opt('--themes', 'dark,light').split(',');
const scale = Number(opt('--scale', '1'));
const HEIGHTS = { 375: 812, 768: 1024 };
mkdirSync(out, { recursive: true });

// ---------------------------------------------------------------- what to shoot
let root;
const jobs = [];
const shot = (page, width, theme, name, extra = {}) => jobs.push({ page, width, theme, name: name || `${basename(page, '.html')}-${width}-${theme}`, ...extra });
if (args.includes('--kit')) {
  root = join(tmpdir(), 'frontend-design-stage');
  rmSync(root, { recursive: true, force: true });
  mkdirSync(join(root, 'site'), { recursive: true });
  cpSync(join(STARTER, 'site', 'ui'), join(root, 'site', 'ui'), { recursive: true });
  for (const f of readdirSync(join(STARTER, 'recipes'))) cpSync(join(STARTER, 'recipes', f), join(root, 'site', f));
  cpSync(join(STARTER, 'look.html'), join(root, 'look.html'));
  for (const f of ['gallery.html', 'icons.html', 'seeded.html']) {
    if (existsSync(join(HERE, f))) writeFileSync(join(root, 'site', f), staged(readFileSync(join(HERE, f), 'utf8')));
  }
  shot('site/gallery.html', 1280, 'dark', 'tile', { force: true, tiles: '.tile' });
  for (const t of themes) {
    shot('site/gallery.html', 1280, t, null, { force: true });
    shot('site/gallery.html', 375, t);
    shot('site/icons.html', 640, t, `icons-${t}-x2`, { scale: 2 });
    shot('site/icons.html', 640, t, `icons-${t}-x1`);
  }
  // Each recipe as it opens, and with its sample data (?seed=1) when it keeps data.
  for (const page of RECIPES) for (const t of themes) for (const w of widths) {
    shot(`site/${page}.html`, w, t);
    if (readFileSync(join(STARTER, 'recipes', `${page}.html`), 'utf8').includes('id="seed"')) shot(`site/${page}.html?seed=1`, w, t, `${page}-seed-${w}-${t}`);
  }
  for (const t of themes) {
    // States that need a click.
    shot('site/settings-form.html', 768, t, `state-settings-errors-${t}`, { run: "document.getElementById('name').value=''; document.getElementById('email').value='mira@'; document.getElementById('save').click();", wait: 300 });
    shot('site/settings-form.html', 768, t, `state-settings-dialog-${t}`, { run: "document.getElementById('close-button').click();", wait: 400, viewportOnly: true });
    shot('site/settings-form.html', 768, t, `state-settings-busy-${t}`, { run: "document.getElementById('save').click();", wait: 200, viewportOnly: true, scrollTo: 'save' });
    shot('site/settings-form.html', 375, t, `state-settings-toast-${t}`, { run: "document.getElementById('save').click();", wait: 1000, viewportOnly: true });
    shot('site/numbers-dashboard.html', 1280, t, `state-dashboard-nomatch-${t}`, { run: "const s=document.getElementById('order-search'); s.value='zzz'; s.dispatchEvent(new Event('input'));", wait: 200 });
    shot('site/list-detail-app.html', 375, t, `state-appshell-menu-${t}`, { run: "document.querySelector('[data-nav-toggle]').click();", wait: 500, viewportOnly: true });
    shot('site/list-detail-app.html', 1280, t, `state-appshell-dialog-${t}`, { run: "document.querySelector('[data-open=cancel]').click();", wait: 400, viewportOnly: true });
    shot('site/list-detail-app.html?seed=1', 375, t, `state-appshell-menu-seed-${t}`, { run: "document.querySelector('[data-nav-toggle]').click();", wait: 500, viewportOnly: true });
  }
  if (existsSync(join(HERE, 'seeded.html'))) {
    for (const w of [375, 1280]) jobs.push({ page: 'look.html', width: 1000, theme: 'dark', name: `look-seeded-${w}`, look: ['site/seeded.html', 'dark', w] });
    jobs.push({ page: 'look.html', width: 1000, theme: 'dark', name: 'look-dashboard-375-light', look: ['site/numbers-dashboard.html', 'light', 375] });
  }
} else if (opt('--site')) {
  const site = resolve(opt('--site'));
  root = dirname(site);
  for (const f of readdirSync(site).filter((x) => x.endsWith('.html'))) for (const t of themes) for (const w of widths) shot(`${basename(site)}/${f}`, w, t);
  // --seed: also shoot every page filled with its sample data (page.html?seed=1).
  if (args.includes('--seed')) for (const f of readdirSync(site).filter((x) => x.endsWith('.html'))) for (const t of themes) for (const w of widths) shot(`${basename(site)}/${f}?seed=1`, w, t, `${basename(f, '.html')}-seed-${w}-${t}`);
  // --run <file.js>: also shoot every page after running that script in it (for example, to put data in localStorage and
  // reload); look.html, asked afterwards, then sees the same browser storage.
  if (opt('--run')) { const code = readFileSync(resolve(opt('--run')), 'utf8'); for (const f of readdirSync(site).filter((x) => x.endsWith('.html'))) for (const t of themes) for (const w of widths) shot(`${basename(site)}/${f}`, w, t, `${basename(f, '.html')}-run-${w}-${t}`, { run: code, wait: 1200 }); }
  // --look: also ask look.html (it must sit next to the folder) about every page at every width and theme.
  if (args.includes('--look')) for (const f of readdirSync(site).filter((x) => x.endsWith('.html'))) for (const t of themes) for (const w of widths) jobs.push({ page: 'look.html', width: 1000, theme: t, name: `look-${basename(f, '.html')}-${w}-${t}`, look: [`${basename(site)}/${f}`, t, w] });
} else {
  console.error('usage: node shoot.mjs --kit | --site <folder>  [--out <folder>] [--widths 375,768,1280] [--themes dark,light]');
  process.exit(2);
}

const only = opt('--only');
if (only) { const keep = jobs.filter((j) => only.split(',').some((p) => j.name.startsWith(p))); jobs.length = 0; jobs.push(...keep); }

// ---------------------------------------------------------------- server and browser
const MIME = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.mjs': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.json': 'application/json', '.svg': 'image/svg+xml', '.png': 'image/png', '.jpg': 'image/jpeg' };
const server = await new Promise((ok) => {
  const s = createServer(async (req, res) => {
    try {
      const url = new URL(req.url, 'http://127.0.0.1');
      const file = resolve(root, '.' + decodeURIComponent(url.pathname));
      if (!file.startsWith(root + sep)) { res.writeHead(403).end(); return; }
      const body = await readFile(file);
      res.writeHead(200, { 'Content-Type': MIME[extname(file).toLowerCase()] || 'application/octet-stream', 'Cache-Control': 'no-store' }).end(body);
    } catch { res.writeHead(404).end(); }
  });
  s.listen(0, '127.0.0.1', () => ok(s));
});
const port = server.address().port;
const edge = ['C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe', 'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe'].find(existsSync);
const profile = join(tmpdir(), `fd-shoot-profile-${process.pid}`);
const browser = spawn(edge, ['--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--no-first-run', '--no-default-browser-check',
  '--disable-extensions', '--disable-sync', '--disable-background-networking', '--disable-component-update', '--hide-scrollbars',
  '--force-color-profile=srgb', '--proxy-server=http://127.0.0.1:9', 'about:blank'], { stdio: 'ignore', windowsHide: true });
let exited = false;
browser.on('exit', () => { exited = true; });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
let debugPort = null;
for (let i = 0; i < 200 && !debugPort; i++) {
  if (exited) throw new Error('Edge exited at startup (run this from PowerShell, not Git Bash)');
  const f = join(profile, 'DevToolsActivePort');
  if (existsSync(f)) debugPort = Number(readFileSync(f, 'utf8').split(/\r?\n/)[0]) || null;
  await sleep(100);
}
const version = await (await fetch(`http://127.0.0.1:${debugPort}/json/version`)).json();
const ws = new WebSocket(version.webSocketDebuggerUrl);
await new Promise((ok) => ws.addEventListener('open', ok, { once: true }));
let nextId = 1;
const pending = new Map();
const listeners = [];
ws.addEventListener('message', (e) => {
  const m = JSON.parse(e.data);
  if (m.id && pending.has(m.id)) { const p = pending.get(m.id); pending.delete(m.id); m.error ? p.fail(new Error(`${p.method}: ${m.error.message}`)) : p.ok(m.result); }
  else if (m.method) for (const l of listeners) l(m);
});
const send = (method, params = {}, sessionId) => new Promise((ok, fail) => { const id = nextId++; pending.set(id, { ok, fail, method }); ws.send(JSON.stringify({ id, method, params, sessionId })); });
const { targetId } = await send('Target.createTarget', { url: 'about:blank' });
const { sessionId } = await send('Target.attachToTarget', { targetId, flatten: true });
const S = (m, p) => send(m, p, sessionId);
const consoleLines = [];
listeners.push((m) => {
  if (m.sessionId !== sessionId) return;
  if (m.method === 'Runtime.consoleAPICalled') consoleLines.push(`${m.params.type}: ${m.params.args.map((a) => a.value ?? a.description).join(' ')}`);
  if (m.method === 'Log.entryAdded' && ['error', 'warning'].includes(m.params.entry.level) && !String(m.params.entry.url).endsWith('/favicon.ico')) consoleLines.push(`${m.params.entry.level} (${m.params.entry.source}): ${m.params.entry.text}${m.params.entry.url ? ' ' + m.params.entry.url : ''}`);
  if (m.method === 'Runtime.exceptionThrown') consoleLines.push(`exception: ${m.params.exceptionDetails.exception?.description || m.params.exceptionDetails.text}`);
});
await S('Page.enable'); await S('Runtime.enable'); await S('Log.enable'); await S('DOM.enable'); await S('CSS.enable');
const evaluate = async (expression) => {
  const r = await S('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
  if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text);
  return r.result.value;
};

const results = { browser: version.Browser, userAgent: version['User-Agent'], shots: [] };
try {
  for (const j of jobs) {
    const viewH = HEIGHTS[j.width] || 800;
    const dsf = j.scale || scale;
    await S('Emulation.setDeviceMetricsOverride', { width: j.width, height: viewH, deviceScaleFactor: dsf, mobile: false });
    await S('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-color-scheme', value: j.theme }, { name: 'prefers-reduced-motion', value: 'no-preference' }] });
    consoleLines.length = 0;
    const loaded = new Promise((ok) => { const l = (m) => { if (m.method === 'Page.loadEventFired' && m.sessionId === sessionId) { listeners.splice(listeners.indexOf(l), 1); ok(); } }; listeners.push(l); });
    await S('Page.navigate', { url: `http://127.0.0.1:${port}/${j.page}` });
    await loaded;
    await sleep(250);
    const info = { name: j.name, page: j.page, width: j.width, theme: j.theme };
    if (j.force) {
      const { root: doc } = await S('DOM.getDocument', { depth: -1 });
      for (const state of ['hover', 'focus-visible', 'focus', 'active']) {
        const { nodeIds } = await S('DOM.querySelectorAll', { nodeId: doc.nodeId, selector: `[data-force~="${state}"]` });
        for (const nodeId of nodeIds) await S('CSS.forcePseudoState', { nodeId, forcedPseudoClasses: state === 'focus-visible' ? ['focus', 'focus-visible'] : [state] });
      }
      await sleep(250);
    }
    if (j.run) { await evaluate(`(async () => { ${j.run} })()`); await sleep(j.wait || 300); }
    if (j.scrollTo) await evaluate(`document.getElementById('${j.scrollTo}').scrollIntoView({ block: 'center' })`);
    if (j.look) { info.look = await evaluate(`look(${j.look.map((x) => JSON.stringify(x)).join(', ')})`); await sleep(200); }
    info.colorScheme = await evaluate("getComputedStyle(document.body).backgroundColor + ' / ' + getComputedStyle(document.body).color");
    if (j.tiles) {
      // One picture per element matching the selector, cut from the whole page.
      const rects = await evaluate(`[...document.querySelectorAll(${JSON.stringify(j.tiles)})].map((el) => { const r = el.getBoundingClientRect(); return { x: r.left + scrollX, y: r.top + scrollY, w: r.width, h: r.height, t: (el.querySelector('h3')?.textContent || '').trim(), col: el.closest('[data-theme]')?.dataset.theme || '' }; })`);
      let k = 0;
      for (const r of rects) {
        const pic = await S('Page.captureScreenshot', { format: 'png', captureBeyondViewport: true, clip: { x: Math.max(0, r.x - 12), y: Math.max(0, r.y - 12), width: r.w + 24, height: r.h + 24, scale: 1 } });
        const slug = `${String(++k).padStart(2, '0')}-${r.col}-${r.t.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '')}`;
        writeFileSync(join(out, `${j.name}-${slug}.png`), Buffer.from(pic.data, 'base64'));
      }
      console.log(`${j.name}: ${rects.length} tiles`);
      continue;
    }
    const { cssContentSize } = await S('Page.getLayoutMetrics');
    let height = j.viewportOnly ? viewH : Math.min(Math.ceil(cssContentSize.height), 12000);
    if (!j.viewportOnly && height > viewH) {
      // Make the window as tall as the page, so sticky and fixed parts sit where they do at the end of a scroll; keep
      // the first height when the page grows with the window (vh units).
      await S('Emulation.setDeviceMetricsOverride', { width: j.width, height, deviceScaleFactor: dsf, mobile: false });
      await sleep(150);
      const again = Math.ceil((await S('Page.getLayoutMetrics')).cssContentSize.height);
      if (again > height + 40) await S('Emulation.setDeviceMetricsOverride', { width: j.width, height: viewH, deviceScaleFactor: dsf, mobile: false }); else height = Math.min(again, 12000);
    }
    info.contentWidth = Math.ceil(cssContentSize.width);
    if (info.contentWidth > j.width) info.overflowX = true;
    const pic = await S('Page.captureScreenshot', { format: 'png', captureBeyondViewport: !j.viewportOnly, clip: { x: 0, y: 0, width: j.width, height, scale: 1 } });
    writeFileSync(join(out, `${j.name}.png`), Buffer.from(pic.data, 'base64'));
    info.height = height;
    info.console = consoleLines.slice();
    results.shots.push(info);
    console.log(`${j.name}.png  ${j.width}x${height}${info.overflowX ? `  OVERFLOW ${info.contentWidth}` : ''}${info.console.length ? `  console: ${info.console.join(' | ')}` : ''}`);
    if (info.look) console.log(`  look: ${JSON.stringify(info.look)}`);
  }
} finally {
  writeFileSync(join(out, 'shots.json'), JSON.stringify(results, null, 2));
  try { await Promise.race([send('Browser.close'), sleep(3000)]); } catch { /* gone */ }
  for (let i = 0; i < 50 && !exited; i++) await sleep(100);
  if (!exited) spawnSync('taskkill.exe', ['/PID', String(browser.pid), '/T', '/F'], { windowsHide: true });
  server.close();
  ws.close();
  for (let i = 0; i < 10; i++) { try { rmSync(profile, { recursive: true, force: true }); break; } catch { await sleep(300); } }
  console.log(`browser: ${results.browser}; ${results.shots.length} pictures in ${out}`);
}
