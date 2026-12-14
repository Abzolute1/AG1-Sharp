// Headless Edge over CDP with a static server for one folder: the smallest base for clicking through a page by script.
// Same launch as selftest\shoot.mjs (throwaway profile, no network beyond 127.0.0.1). Run from PowerShell.
import { spawn, spawnSync } from 'node:child_process';
import { createServer } from 'node:http';
import { existsSync, readFileSync, rmSync } from 'node:fs';
import { readFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { extname, join, resolve, sep } from 'node:path';

const MIME = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.mjs': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.json': 'application/json', '.svg': 'image/svg+xml', '.png': 'image/png' };
export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

export async function open(rootDir) {
  const root = resolve(rootDir);
  const server = await new Promise((ok) => {
    const s = createServer(async (req, res) => {
      try {
        const file = resolve(root, '.' + decodeURIComponent(new URL(req.url, 'http://x').pathname));
        if (!file.startsWith(root + sep)) { res.writeHead(403).end(); return; }
        const body = await readFile(file);
        res.writeHead(200, { 'Content-Type': MIME[extname(file).toLowerCase()] || 'application/octet-stream', 'Cache-Control': 'no-store' }).end(body);
      } catch { res.writeHead(404).end(); }
    });
    s.listen(0, '127.0.0.1', () => ok(s));
  });
  const port = server.address().port;
  const edge = ['C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe', 'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe'].find(existsSync);
  const profile = join(tmpdir(), `fd-fn-profile-${process.pid}-${Date.now()}`);
  const proc = spawn(edge, ['--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--no-first-run', '--no-default-browser-check',
    '--disable-extensions', '--disable-sync', '--disable-background-networking', '--disable-component-update', '--hide-scrollbars',
    '--proxy-server=http://127.0.0.1:9', 'about:blank'], { stdio: 'ignore', windowsHide: true });
  let exited = false;
  proc.on('exit', () => { exited = true; });
  let dport = null;
  for (let i = 0; i < 200 && !dport; i++) {
    if (exited) throw new Error('Edge exited at startup (run this from PowerShell, not Git Bash)');
    const f = join(profile, 'DevToolsActivePort');
    // Edge may still hold the file open while writing it (EBUSY): try again on the next round.
    if (existsSync(f)) { try { dport = Number(readFileSync(f, 'utf8').split(/\r?\n/)[0]) || null; } catch { dport = null; } }
    await sleep(100);
  }
  const version = await (await fetch(`http://127.0.0.1:${dport}/json/version`)).json();
  const ws = new WebSocket(version.webSocketDebuggerUrl);
  await new Promise((ok) => ws.addEventListener('open', ok, { once: true }));
  let id = 1;
  const pending = new Map();
  const listeners = [];
  ws.addEventListener('message', (e) => {
    const m = JSON.parse(e.data);
    if (m.id && pending.has(m.id)) { const p = pending.get(m.id); pending.delete(m.id); m.error ? p.fail(new Error(`${p.method}: ${m.error.message}`)) : p.ok(m.result); }
    else if (m.method) for (const l of listeners) l(m);
  });
  const send = (method, params = {}, sessionId) => new Promise((ok, fail) => { const n = id++; pending.set(n, { ok, fail, method }); ws.send(JSON.stringify({ id: n, method, params, sessionId })); });
  const { targetId } = await send('Target.createTarget', { url: 'about:blank' });
  const { sessionId } = await send('Target.attachToTarget', { targetId, flatten: true });
  const S = (m, p) => send(m, p, sessionId);
  const console = [];
  listeners.push((m) => {
    if (m.sessionId !== sessionId) return;
    if (m.method === 'Runtime.exceptionThrown') console.push(`exception: ${m.params.exceptionDetails.exception?.description || m.params.exceptionDetails.text}`);
    if (m.method === 'Runtime.consoleAPICalled' && ['error', 'warning', 'assert'].includes(m.params.type)) console.push(`${m.params.type}: ${m.params.args.map((a) => a.value ?? a.description).join(' ')}`);
    if (m.method === 'Log.entryAdded' && m.params.entry.level === 'error' && !String(m.params.entry.url).endsWith('/favicon.ico')) console.push(`log: ${m.params.entry.text} ${m.params.entry.url || ''}`);
  });
  await S('Page.enable'); await S('Runtime.enable'); await S('Log.enable');
  // A page's dialogs (alert, confirm, prompt) are answered by the scenario through page.dialogAnswer.
  const page = { console, dialogs: [], dialogAnswer: { accept: true, text: '' } };
  listeners.push((m) => {
    if (m.sessionId === sessionId && m.method === 'Page.javascriptDialogOpening') {
      page.dialogs.push(`${m.params.type}: ${m.params.message}`);
      S('Page.handleJavaScriptDialog', { accept: page.dialogAnswer.accept, promptText: page.dialogAnswer.text }).catch(() => {});
    }
  });
  page.size = async (width, height = 900) => S('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false });
  page.goto = async (path) => {
    const loaded = new Promise((ok) => { const l = (m) => { if (m.method === 'Page.loadEventFired' && m.sessionId === sessionId) { listeners.splice(listeners.indexOf(l), 1); ok(); } }; listeners.push(l); });
    await S('Page.navigate', { url: `http://127.0.0.1:${port}/${path}` });
    await loaded; await sleep(400);
  };
  page.reload = async () => {
    const loaded = new Promise((ok) => { const l = (m) => { if (m.method === 'Page.loadEventFired' && m.sessionId === sessionId) { listeners.splice(listeners.indexOf(l), 1); ok(); } }; listeners.push(l); });
    await S('Page.reload', {}); await loaded; await sleep(400);
  };
  page.eval = async (expression) => {
    const r = await S('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
    if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text);
    return r.result.value;
  };
  page.type = async (text) => { await S('Input.insertText', { text }); await sleep(50); };
  page.key = async (key) => {
    const codes = { Enter: 13, Escape: 27, Tab: 9 };
    for (const type of ['keyDown', 'keyUp']) await S('Input.dispatchKeyEvent', { type, key, code: key, windowsVirtualKeyCode: codes[key], nativeVirtualKeyCode: codes[key], text: key === 'Enter' && type === 'keyDown' ? '\r' : undefined });
    await sleep(150);
  };
  page.close = async () => {
    try { await Promise.race([send('Browser.close'), sleep(3000)]); } catch { /* gone */ }
    for (let i = 0; i < 50 && !exited; i++) await sleep(100);
    if (!exited) spawnSync('taskkill.exe', ['/PID', String(proc.pid), '/T', '/F'], { windowsHide: true });
    server.close(); ws.close();
    for (let i = 0; i < 10; i++) { try { rmSync(profile, { recursive: true, force: true }); break; } catch { await sleep(300); } }
  };
  page.version = version.Browser;
  return page;
}
