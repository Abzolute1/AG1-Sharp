// Exports the film of a workspace (index.html + player.mjs + film/film.mjs) as PNG frames and, when ffmpeg is on
// PATH, an H.264 video (code-to-video skill). The owner runs it, outside any sandbox; the model never does. It is kept
// with the skill's trials, not in the bundled skill: a session needs no browser and no renderer.
//
//   In PowerShell:   node <AG1 source>\fixtures\skill-trials\code-to-video\render\render.mjs [<workspace>] [--out <folder>] [--every N] [--frames 0,450,929]
//   The workspace defaults to the current folder.
//
// Needs: Node 22 or later; Microsoft Edge (or Google Chrome) installed; ffmpeg on PATH is optional (without it you get
// the frames and a contact sheet, no video). No npm packages, nothing downloaded, no network beyond 127.0.0.1.
// Start it from PowerShell or cmd: started from Git Bash, Edge has been seen to exit at startup on Windows.
//
// It serves the workspace from a node:http server on 127.0.0.1, starts Edge (or, failing that, Chrome) headless with a
// throwaway profile under the output folder, opens index.html?frame=N for each frame over the DevTools protocol, waits
// for window.__frameReady and saves Page.captureScreenshot of the 1280x720 canvas as frames/000001.png and so on
// (000001 is the first frame rendered). It then closes the browser it started, and only that one. Afterwards, in the
// output folder (default: video\ in the workspace): film.mp4 if ffmpeg is on PATH (it is never downloaded),
// contact-sheet.html (every 15th frame with its time and scene) and summary.json in every case.
// --frames a,b,c renders only those frames (no video then). --software keeps WebGL off the graphics card (SwiftShader;
// slower) and stops before rendering unless the browser reports a software WebGL renderer. For a 3D film (the kit's stage3d) each frame's pixel
// checks (window.__look3d: blank, unlit, cut off, no WebGL) go into summary.json and their problems are printed.
import { spawn, spawnSync } from 'node:child_process';
import { createServer } from 'node:http';
import { existsSync, mkdirSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { readFile } from 'node:fs/promises';
import { basename, dirname, extname, join, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = dirname(fileURLToPath(import.meta.url));
const started = Date.now();

// ---------------------------------------------------------------------------------------------------------------
// Arguments
// ---------------------------------------------------------------------------------------------------------------
function usage(message) {
  if (message) console.error(`render.mjs: ${message}`);
  console.error('usage: node render.mjs [<workspace, default: this folder>] [--out <folder>] [--every N] [--frames a,b,c] [--software]');
  process.exit(2);
}
function stop(message, code = 3) {
  console.error(`render.mjs: ${message}`);
  process.exit(code);
}

const nodeMajor = Number(process.versions.node.split('.')[0]);
if (nodeMajor < 22 || typeof WebSocket === 'undefined') {
  stop(`this needs Node 22 or later (it uses Node's built-in WebSocket); this is Node ${process.versions.node} at ${process.execPath}. Install a current Node or run it with a newer node.exe.`);
}
const fromGitBash = Boolean(process.env.MSYSTEM) || /bash/i.test(process.env.SHELL || '');
if (fromGitBash) {
  console.warn('render.mjs: this looks like Git Bash. Edge has been seen to exit at startup when started from Git Bash; if that happens, run the same command from PowerShell.');
}
const argv = process.argv.slice(2);
let workspace = null;
let every = 1;
let out = null;
let only = null;
let software = false;
for (let i = 0; i < argv.length; i++) {
  const a = argv[i];
  if (a === '--every') { every = Number(argv[++i]); if (!Number.isInteger(every) || every < 1) usage('--every needs a whole number of 1 or more'); }
  else if (a === '--out') { out = argv[++i]; if (!out) usage('--out needs a folder'); }
  else if (a === '--software') software = true;
  else if (a === '--frames') { only = String(argv[++i] || '').split(',').map(Number).sort((x, y) => x - y); if (!only.length || !only.every((f) => Number.isInteger(f) && f >= 0)) usage('--frames needs frame numbers such as 0,450,929'); }
  else if (a === '--help' || a === '-h') usage();
  else if (a.startsWith('--')) usage(`unknown option ${a}`);
  else if (workspace === null) workspace = a;
  else usage(`unexpected argument ${a}`);
}
// Default: the folder it is run from.
workspace = resolve(workspace ?? process.cwd());
for (const required of ['index.html', 'player.mjs', join('film', 'film.mjs')]) {
  if (!existsSync(join(workspace, required))) {
    usage(`${join(workspace, required)} does not exist. Run this from the film's workspace (the folder with index.html and film\\), or name that folder as the first argument.`);
  }
}
out = resolve(out || join(workspace, 'video'));
const framesDir = join(out, 'frames');
mkdirSync(framesDir, { recursive: true });
for (const name of readdirSync(framesDir)) if (/^\d{6}\.png$/.test(name)) rmSync(join(framesDir, name));
for (const name of ['film.mp4', 'contact-sheet.html', 'summary.json']) rmSync(join(out, name), { force: true });

// ---------------------------------------------------------------------------------------------------------------
// Browser
// ---------------------------------------------------------------------------------------------------------------
function findBrowser() {
  const pf = process.env.ProgramFiles || 'C:\\Program Files';
  const pf86 = process.env['ProgramFiles(x86)'] || 'C:\\Program Files (x86)';
  const local = process.env.LOCALAPPDATA || '';
  const candidates = [
    ['Microsoft Edge', join(pf86, 'Microsoft', 'Edge', 'Application', 'msedge.exe')],
    ['Microsoft Edge', join(pf, 'Microsoft', 'Edge', 'Application', 'msedge.exe')],
    ['Microsoft Edge', local && join(local, 'Microsoft', 'Edge', 'Application', 'msedge.exe')],
    ['Google Chrome', join(pf, 'Google', 'Chrome', 'Application', 'chrome.exe')],
    ['Google Chrome', join(pf86, 'Google', 'Chrome', 'Application', 'chrome.exe')],
    ['Google Chrome', local && join(local, 'Google', 'Chrome', 'Application', 'chrome.exe')],
  ];
  for (const [name, path] of candidates) if (path && existsSync(path)) return { name, path };
  return null;
}

function findOnPath(command) {
  const r = spawnSync('where.exe', [command], { encoding: 'utf8', windowsHide: true });
  if (r.status !== 0) return null;
  return r.stdout.split(/\r?\n/).map((l) => l.trim()).find(Boolean) || null;
}

// ---------------------------------------------------------------------------------------------------------------
// Static server for the workspace (ES modules do not load from file:)
// ---------------------------------------------------------------------------------------------------------------
const MIME = { '.html': 'text/html; charset=utf-8', '.mjs': 'text/javascript; charset=utf-8', '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8', '.json': 'application/json; charset=utf-8', '.png': 'image/png', '.svg': 'image/svg+xml', '.md': 'text/plain; charset=utf-8' };
function startServer(root) {
  return new Promise((resolveServer) => {
    const server = createServer(async (req, res) => {
      try {
        const url = new URL(req.url, 'http://127.0.0.1');
        const file = resolve(root, '.' + decodeURIComponent(url.pathname === '/' ? '/index.html' : url.pathname));
        if (file !== root && !file.startsWith(root + sep)) { res.writeHead(403).end(); return; }
        const body = await readFile(file);
        res.writeHead(200, { 'Content-Type': MIME[extname(file).toLowerCase()] || 'application/octet-stream', 'Cache-Control': 'no-store' });
        res.end(body);
      } catch {
        res.writeHead(404).end();
      }
    });
    server.listen(0, '127.0.0.1', () => resolveServer(server));
  });
}

// ---------------------------------------------------------------------------------------------------------------
// A minimal DevTools protocol client
// ---------------------------------------------------------------------------------------------------------------
class Cdp {
  constructor(url) {
    this.nextId = 1;
    this.pending = new Map();
    this.listeners = [];
    this.ws = new WebSocket(url);
    this.opened = new Promise((ok, fail) => {
      this.ws.addEventListener('open', ok, { once: true });
      this.ws.addEventListener('error', () => fail(new Error(`could not connect to ${url}`)), { once: true });
    });
    this.ws.addEventListener('message', (event) => {
      const msg = JSON.parse(event.data);
      if (msg.id && this.pending.has(msg.id)) {
        const { ok, fail, method } = this.pending.get(msg.id);
        this.pending.delete(msg.id);
        if (msg.error) fail(new Error(`${method}: ${msg.error.message}`));
        else ok(msg.result);
      } else if (msg.method) {
        for (const l of this.listeners.slice()) l(msg);
      }
    });
    this.ws.addEventListener('close', () => {
      for (const { fail, method } of this.pending.values()) fail(new Error(`${method}: the DevTools connection closed`));
      this.pending.clear();
    });
  }
  send(method, params = {}, sessionId) {
    const id = this.nextId++;
    return new Promise((ok, fail) => {
      this.pending.set(id, { ok, fail, method });
      this.ws.send(JSON.stringify(sessionId ? { id, method, params, sessionId } : { id, method, params }));
    });
  }
  once(method, sessionId, timeoutMs) {
    return new Promise((ok, fail) => {
      const timer = setTimeout(() => { remove(); fail(new Error(`timed out waiting for ${method}`)); }, timeoutMs);
      const listener = (msg) => {
        if (msg.method === method && (!sessionId || msg.sessionId === sessionId)) { remove(); ok(msg.params); }
      };
      const remove = () => { clearTimeout(timer); this.listeners = this.listeners.filter((l) => l !== listener); };
      this.listeners.push(listener);
    });
  }
  close() { try { this.ws.close(); } catch { /* already closed */ } }
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function waitFor(fn, timeoutMs, what) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const value = await fn();
    if (value) return value;
    if (Date.now() > deadline) throw new Error(`timed out after ${timeoutMs / 1000} s waiting for ${what}`);
    await sleep(25);
  }
}

// ---------------------------------------------------------------------------------------------------------------
// Main
// ---------------------------------------------------------------------------------------------------------------
const summary = {
  workspace, out, every, browser: null, framesWritten: 0, filmFrames: null, frames: [], errors: [],
  secondsRendering: null, secondsTotal: null, msPerFrame: null, videoMade: false, video: null, ffmpeg: null,
  contactSheet: null, note: null,
};

const browserInfo = findBrowser();
if (!browserInfo) {
  console.error('render.mjs: neither Microsoft Edge nor Google Chrome was found in Program Files or LocalAppData; nothing was rendered. Install Edge (or Chrome) and run this again.');
  summary.note = 'No Edge or Chrome found; nothing rendered.';
  writeFileSync(join(out, 'summary.json'), JSON.stringify(summary, null, 2));
  process.exit(3);
}
summary.browser = browserInfo;

const server = await startServer(workspace);
const port = server.address().port;
const profile = join(out, `browser-profile-${process.pid}-${Date.now()}`);
mkdirSync(profile, { recursive: true });
const browserArgs = [
  '--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`,
  '--no-first-run', '--no-default-browser-check', '--disable-extensions', '--disable-sync', '--disable-default-apps',
  '--disable-background-networking', '--disable-component-update', '--disable-client-side-phishing-detection',
  '--disable-domain-reliability', '--disable-features=Translate,OptimizationHints,MediaRouter,AutofillServerCommunication,msSmartScreenProtection',
  '--no-pings', '--metrics-recording-only', '--mute-audio', '--hide-scrollbars', '--force-color-profile=srgb',
  '--force-device-scale-factor=1', '--window-size=1280,720',
  ...(software ? ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--disable-gpu'] : []),
  // Everything that is not loopback goes to a closed local port: the browser has no way out to the network.
  '--proxy-server=http://127.0.0.1:9',
  'about:blank',
];
const browser = spawn(browserInfo.path, browserArgs, { stdio: 'ignore', windowsHide: true });
let browserExited = false;
browser.on('exit', () => { browserExited = true; });
console.log(`browser: ${browserInfo.name} (${browserInfo.path}), headless, process ${browser.pid}, profile ${profile}`);
console.log(`serving ${workspace} on http://127.0.0.1:${port}/`);

// The browser's own processes, by process id: every process whose command line names this run's throwaway profile. The process
// started above can hand the browser to a child and exit, at startup or later (2026-12-11: two headless Edge trees started from a
// render folder were still running a day after the render); its tree is then no longer under it, so the profile finds them.
function profileProcesses() {
  const image = basename(browserInfo.path).replace(/'/g, '');
  const r = spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command',
    `Get-CimInstance Win32_Process -Filter "Name='${image}'" | ForEach-Object { [string]$_.ProcessId + [char]9 + $_.CommandLine }`],
  { encoding: 'utf8', windowsHide: true });
  const wanted = profile.toLowerCase();
  return (r.stdout || '').split(/\r?\n/)
    .map((line) => line.split('\t'))
    .filter(([, command]) => command && command.toLowerCase().includes(wanted))
    .map(([pid]) => Number(pid))
    .filter((pid) => Number.isInteger(pid) && pid > 0);
}

let cdp = null;
let leftRunning = [];
async function shutdown() {
  if (cdp) {
    try { await Promise.race([cdp.send('Browser.close'), sleep(3000)]); } catch { /* it may already be gone */ }
    cdp.close();
  }
  const deadline = Date.now() + 8000;
  while (!browserExited && Date.now() < deadline) await sleep(100);
  if (!browserExited) {
    // Only the process tree this script launched, by its process id.
    spawnSync('taskkill.exe', ['/PID', String(browser.pid), '/T', '/F'], { windowsHide: true });
    const killDeadline = Date.now() + 5000;
    while (!browserExited && Date.now() < killDeadline) await sleep(100);
  }
  // Then whatever of this run's browser still runs, also when the render failed or the started process exited first, each by its
  // process id; never a browser of another profile.
  for (let attempt = 0; attempt < 3; attempt++) {
    leftRunning = profileProcesses();
    if (leftRunning.length === 0) break;
    for (const pid of leftRunning) spawnSync('taskkill.exe', ['/PID', String(pid), '/T', '/F'], { windowsHide: true });
    await sleep(500);
  }
  server.close();
  for (let attempt = 0; attempt < 10; attempt++) {
    try { rmSync(profile, { recursive: true, force: true }); break; } catch { await sleep(300); }
  }
}
process.on('SIGINT', async () => { await shutdown(); process.exit(130); });

let failed = false;
try {
  const activePort = join(profile, 'DevToolsActivePort');
  const debugPort = await waitFor(() => {
    if (browserExited) {
      throw new Error(`${browserInfo.name} exited during startup. ${fromGitBash ? 'You started this from Git Bash, where that is known to happen: run the same command from PowerShell.' : 'If you started this from Git Bash, run it from PowerShell instead; if it is already PowerShell, close other headless Edge windows started by scripts and try again.'} A sandboxed process cannot start the browser at all: the renderer must run with your own rights.`);
    }
    if (!existsSync(activePort)) return null;
    const first = readFileSync(activePort, 'utf8').split(/\r?\n/)[0];
    return /^\d+$/.test(first) ? Number(first) : null;
  }, 20000, 'the browser\'s DevTools port');
  const version = await (await fetch(`http://127.0.0.1:${debugPort}/json/version`)).json();
  cdp = new Cdp(version.webSocketDebuggerUrl);
  await cdp.opened;
  const { targetId } = await cdp.send('Target.createTarget', { url: 'about:blank' });
  const { sessionId } = await cdp.send('Target.attachToTarget', { targetId, flatten: true });
  const S = (method, params) => cdp.send(method, params, sessionId);
  await S('Page.enable');
  await S('Runtime.enable');
  await S('Emulation.setDeviceMetricsOverride', { width: 1280, height: 720, deviceScaleFactor: 1, mobile: false });

  const evaluate = async (expression) => (await S('Runtime.evaluate', { expression, returnByValue: true })).result.value;
  async function open(frame) {
    const loaded = cdp.once('Page.loadEventFired', sessionId, 20000);
    const nav = await S('Page.navigate', { url: `http://127.0.0.1:${port}/index.html?frame=${frame}` });
    if (nav.errorText) throw new Error(`navigation failed: ${nav.errorText}`);
    await loaded;
    return waitFor(() => evaluate('window.__frameReady === true ? "ready" : (window.__frameError ? "error" : "")'), 20000, `frame ${frame} to be ready`);
  }

  // With --software: the browser's own WebGL renderer string must name a software renderer, or nothing is rendered.
  if (software) {
    await S('Page.navigate', { url: 'about:blank' });
    const gl = await evaluate("(() => { const c = document.createElement('canvas'); const g = c.getContext('webgl2') || c.getContext('webgl'); if (!g) return 'no WebGL'; const d = g.getExtension('WEBGL_debug_renderer_info'); return String(d ? g.getParameter(d.UNMASKED_RENDERER_WEBGL) : g.getParameter(g.RENDERER)); })()");
    console.log(`WebGL renderer: ${gl}`);
    summary.webglRenderer = gl;
    if (!/swiftshader|software|llvmpipe|warp/i.test(gl)) throw new Error(`--software was asked for but the WebGL renderer is "${gl}"; nothing rendered`);
  }
  // Frame 0 first: it also tells us the film's length, scenes and size.
  let state = await open(0);
  const film = await evaluate('window.__film ? JSON.stringify(window.__film) : null');
  if (!film) throw new Error(`the player could not load the film: ${await evaluate('String(window.__frameError || "unknown error")')}`);
  const info = JSON.parse(film);
  const { meta, scenes, total } = info;
  summary.filmFrames = total;
  summary.title = meta.title;
  summary.fps = meta.fps;
  summary.scenes = scenes;
  if (meta.width !== 1280 || meta.height !== 720) {
    await S('Emulation.setDeviceMetricsOverride', { width: meta.width, height: meta.height, deviceScaleFactor: 1, mobile: false });
  }
  const sceneAt = (t) => (scenes.find((s) => t >= s.start && t < s.end) || scenes[scenes.length - 1] || { name: '?' }).name;

  const renderStart = Date.now();
  let sequence = 0;
  const wanted = only ? only.filter((f) => f < total) : Array.from({ length: Math.ceil(total / every) }, (_, k) => k * every);
  for (const frame of wanted) {
    if (frame !== 0) state = await open(frame);
    const look3d = JSON.parse(await evaluate('JSON.stringify(window.__look3d ?? null)'));
    if (look3d) for (const p of look3d.problems) console.error(`frame ${frame}: 3D check: ${p}`);
    sequence += 1;
    const name = `${String(sequence).padStart(6, '0')}.png`;
    if (state === 'error') {
      const message = await evaluate('String(window.__frameError)');
      summary.errors.push({ frame, message });
      console.error(`frame ${frame}: ${message.split('\n')[0]}`);
    }
    const shot = await S('Page.captureScreenshot', { format: 'png', clip: { x: 0, y: 0, width: meta.width, height: meta.height, scale: 1 }, captureBeyondViewport: false });
    writeFileSync(join(framesDir, name), Buffer.from(shot.data, 'base64'));
    summary.frames.push({ file: `frames/${name}`, frame, t: Math.round((frame / meta.fps) * 1000) / 1000, scene: sceneAt(frame / meta.fps), ...(look3d ? { look3d } : {}) });
    summary.framesWritten = sequence;
    if (sequence % 50 === 0) {
      const rate = (Date.now() - renderStart) / sequence;
      console.log(`  ${sequence} frames written (frame ${frame} of ${total}), ${rate.toFixed(0)} ms per frame`);
    }
  }
  summary.secondsRendering = (Date.now() - renderStart) / 1000;
  summary.msPerFrame = Math.round((summary.secondsRendering * 1000) / Math.max(1, sequence));
} catch (error) {
  failed = true;
  summary.errors.push({ frame: null, message: String(error && error.message ? error.message : error) });
  console.error(`render.mjs: ${error && error.message ? error.message : error}`);
} finally {
  await shutdown();
}
console.log(`browser closed (process ${browser.pid} ${browserExited ? 'exited' : 'is STILL RUNNING'}${leftRunning.length ? `; processes of its profile STILL RUNNING: ${leftRunning.join(', ')}` : ''})`);
if (!browserExited || leftRunning.length) summary.errors.push({ frame: null, message: `the browser could not be ended: ${[...(browserExited ? [] : [browser.pid]), ...leftRunning].join(', ')}` });

// ---------------------------------------------------------------------------------------------------------------
// Video or contact sheet
// ---------------------------------------------------------------------------------------------------------------
if (summary.framesWritten > 0) {
  const ffmpeg = only ? null : findOnPath('ffmpeg');
  summary.ffmpeg = ffmpeg;
  if (ffmpeg) {
    const rate = (summary.fps || 30) / every;
    const video = join(out, 'film.mp4');
    const r = spawnSync(ffmpeg, ['-hide_banner', '-loglevel', 'error', '-y', '-framerate', String(rate), '-i', join(framesDir, '%06d.png'),
      '-c:v', 'libx264', '-preset', 'slow', '-crf', '18', '-pix_fmt', 'yuv420p', '-movflags', '+faststart', '-r', String(rate), video],
    { encoding: 'utf8', windowsHide: true });
    if (r.status === 0 && existsSync(video)) {
      summary.videoMade = true;
      summary.video = video;
      console.log(`video: ${video} (${(statSync(video).size / 1e6).toFixed(1)} MB, ${rate} fps)`);
    } else {
      summary.errors.push({ frame: null, message: `ffmpeg failed: ${(r.stderr || '').trim().split('\n').slice(-3).join(' ')}` });
      console.error('ffmpeg failed; see summary.json');
    }
  } else {
    if (!only) console.log(`ffmpeg is not on PATH, so no video was made (it is never downloaded). The frames are in ${framesDir}; contact-sheet.html shows every 15th. Put ffmpeg on PATH and run this again for film.mp4.`);
  }

  // Contact sheet: the first rendered frame of every 15-frame stretch, with its time and scene.
  const picked = [];
  let lastBucket = -1;
  for (const f of summary.frames) {
    const bucket = Math.floor(f.frame / 15);
    if (bucket !== lastBucket) { picked.push(f); lastBucket = bucket; }
  }
  const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const sheet = `<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><title>Contact sheet: ${esc(summary.title || basename(workspace))}</title>
<style>
  body { margin: 0; padding: 24px; background: #0b0c0e; color: #c9ccd1; font: 13px/1.4 "Segoe UI", system-ui, sans-serif; }
  h1 { font-weight: 600; font-size: 18px; color: #e6e8eb; margin: 0 0 4px; }
  p { margin: 0 0 20px; color: #8b9096; }
  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(256px, 1fr)); gap: 14px; }
  figure { margin: 0; }
  img { width: 100%; display: block; border-radius: 4px; background: #000; }
  figcaption { margin-top: 4px; font-variant-numeric: tabular-nums; color: #8b9096; }
  figcaption b { color: #e6e8eb; font-weight: 600; }
</style></head><body>
<h1>${esc(summary.title || basename(workspace))}</h1>
<p>${esc(workspace)} &middot; ${summary.framesWritten} frames rendered${every > 1 ? ` (every ${every}th)` : ''} &middot; every 15th frame shown${summary.videoMade ? ' &middot; <a style="color:#8ab4f8" href="film.mp4">film.mp4</a>' : ' &middot; no video (ffmpeg not on PATH)'}</p>
<div class="grid">
${picked.map((f) => `<figure><img loading="lazy" src="${esc(f.file)}" alt="frame ${f.frame}"><figcaption><b>${f.t.toFixed(2)} s</b> &middot; frame ${f.frame} &middot; ${esc(f.scene)}</figcaption></figure>`).join('\n')}
</div></body></html>
`;
  writeFileSync(join(out, 'contact-sheet.html'), sheet);
  summary.contactSheet = join(out, 'contact-sheet.html');
}

summary.secondsTotal = (Date.now() - started) / 1000;
writeFileSync(join(out, 'summary.json'), JSON.stringify(summary, null, 2));
console.log(`${summary.framesWritten} frames written to ${framesDir} in ${summary.secondsRendering ?? '?'} s (${summary.msPerFrame ?? '?'} ms per frame); total ${summary.secondsTotal} s`);
console.log(`summary: ${join(out, 'summary.json')}`);
if (summary.contactSheet) console.log(`contact sheet: ${summary.contactSheet}`);
process.exitCode = failed || summary.errors.length ? 1 : 0;
