// Clicks through a habit tracker the way a person would and reports each step. It knows nothing of the page's code:
// it finds the add field, a habit's row, and buttons by what they say (text, aria-label, title), and checks the result
// both on the page and in localStorage.
//   node habits.mjs <folder that holds site\index.html> [--json <file>]
import { writeFileSync } from 'node:fs';
import { open, sleep } from './browser.mjs';

const dir = process.argv[2];
const jsonOut = process.argv.includes('--json') ? process.argv[process.argv.indexOf('--json') + 1] : null;
const page = await open(dir);
const steps = [];
const step = (name, ok, note = '') => { steps.push({ name, ok, note }); console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${note ? '  - ' + note : ''}`); };

const HELP = `(() => {
  if (window.__t) return;
  const vis = (el) => !!el && el.getClientRects().length > 0 && getComputedStyle(el).visibility !== 'hidden' && (el.checkVisibility ? el.checkVisibility() : true);
  const label = (el) => [el.getAttribute('aria-label'), el.getAttribute('title'), el.textContent, el.value && el.type !== 'text' ? el.value : ''].filter(Boolean).join(' ').replace(/\\s+/g, ' ').trim();
  const buttons = (root) => [...root.querySelectorAll('button, [role=button], [role=checkbox], input[type=checkbox], a[href]')].filter(vis);
  const item = (text) => {
    const all = [...document.querySelectorAll('body *')].filter((e) => vis(e) && !e.matches('dialog:not([open]) *') && e.textContent.includes(text) && buttons(e).length >= 2);
    let el = all.sort((a, b) => a.querySelectorAll('*').length - b.querySelectorAll('*').length)[0] || null;
    // Grow to the whole row: up until the parent holds another habit (window.__names) or the add field.
    const others = (window.__names || []).filter((o) => o !== text && !o.includes(text) && !text.includes(o));
    while (el && el.parentElement && el.parentElement !== document.body && !el.parentElement.contains(addField()) && !others.some((o) => el.parentElement.textContent.includes(o))) el = el.parentElement;
    return el;
  };
  const fields = () => [...document.querySelectorAll('input:not([type]), input[type=text], input[type=search], textarea')].filter(vis);
  const addField = () => { const f = fields(); return f.find((x) => /habit|add|new|name/i.test([x.placeholder, x.getAttribute('aria-label'), x.id, x.name, x.labels?.[0]?.textContent].join(' '))) || f[0] || null; };
  const storeText = () => { let s = ''; for (let i = 0; i < localStorage.length; i++) s += localStorage.getItem(localStorage.key(i)) + '\\n'; return s; };
  // The stored object that holds a habit's name, as text (any shape: an array of objects with a name field).
  const stored = (name) => {
    let hit = null;
    const walk = (v) => { if (hit || !v || typeof v !== 'object') return; if (Object.values(v).some((x) => x === name)) { hit = v; return; } Object.values(v).forEach(walk); };
    for (let i = 0; i < localStorage.length; i++) { try { walk(JSON.parse(localStorage.getItem(localStorage.key(i)))); } catch {} }
    return hit ? JSON.stringify(hit) : null;
  };
  const openDialog = () => [...document.querySelectorAll('dialog[open], [role=dialog], [role=alertdialog]')].find(vis) || null;
  window.__t = { vis, label, buttons, item, fields, addField, storeText, stored, openDialog };
})();`;
const NAMES = [];
const T = async (expr) => { await page.eval(HELP); await page.eval(`window.__names = ${JSON.stringify(NAMES)}`); return page.eval(expr); };
const count = (s, k) => s.split(k).length - 1;
const pad = (n) => String(n).padStart(2, '0');
const dkey = (back) => { const d = new Date(); d.setDate(d.getDate() - back); return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`; };
const yesterdayNum = (() => { const d = new Date(); d.setDate(d.getDate() - 1); return d.getDate(); })();

async function add(name) {
  NAMES.push(name);
  const found = await T(`(() => { const f = __t.addField(); if (!f) return false; f.focus(); f.value = ''; f.dispatchEvent(new Event('input', { bubbles: true })); return true; })()`);
  if (!found) return 'no text field to type in';
  await page.type(name); await page.key('Enter'); await sleep(300);
  if (!(await T(`!!__t.item(${JSON.stringify(name)})`))) {
    // Enter did nothing: press the add button next to the field, as a person would.
    const clicked = await T(`(() => { const f = __t.addField(); let root = f; for (let i = 0; i < 4 && root; i++) { root = root.parentElement; const b = root && __t.buttons(root).find((x) => /add|create|save/i.test(__t.label(x))); if (b) { b.click(); return __t.label(b); } } return null; })()`);
    await sleep(300);
    if (!(await T(`!!__t.item(${JSON.stringify(name)})`))) return `not on the page after Enter${clicked ? ` and after pressing "${clicked}"` : ''}`;
    return `ok (Enter did nothing; added with "${clicked}")`;
  }
  return 'ok';
}
async function press(name, pattern, exclude = null) {
  return T(`(() => { const it = __t.item(${JSON.stringify(name)}); if (!it) return { error: 'row not found' };
    const b = __t.buttons(it).find((x) => ${pattern}.test(__t.label(x)) && !(${exclude || 'null'}?.test(__t.label(x))));
    if (!b) return { error: 'no button matching ${String(pattern).replace(/'/g, '')} in the row; buttons: ' + __t.buttons(it).map(__t.label).slice(0, 12).join(' | ') };
    const label = __t.label(b); b.click(); return { label }; })()`);
}

try {
  await page.size(1280);
  await page.goto('site/index.html');
  step('loads without errors', page.console.length === 0, page.console.join(' | '));
  const emptyText = await T(`document.body.innerText`);
  step('empty state says something useful', /no habits|nothing|first habit|get started|empty|add one|start/i.test(emptyText), '');

  const A = 'Drink water', B = 'Stretch for ten minutes';
  let r = await add(A); step(`add "${A}"`, r.startsWith('ok') && !!(await T(`__t.stored(${JSON.stringify(A)})`)), r);
  r = await add(B); step(`add "${B}"`, r.startsWith('ok') && !!(await T(`__t.stored(${JSON.stringify(B)})`)), r);

  let before = await T(`__t.stored(${JSON.stringify(A)}) || ''`);
  r = await press(A, '/today/i');
  await sleep(300);
  let after = await T(`__t.stored(${JSON.stringify(A)}) || ''`);
  step('tick today', !r.error && count(after, dkey(0)) > count(before, dkey(0)), r.error || `pressed "${r.label}"; stored ${after.slice(0, 160)}`);

  before = after;
  r = await press(A, `new RegExp('\\\\b${yesterdayNum}\\\\b')`, '/today/i');
  await sleep(300);
  after = await T(`__t.stored(${JSON.stringify(A)}) || ''`);
  step('tick yesterday', !r.error && count(after, dkey(1)) > count(before, dkey(1)), r.error || `pressed "${r.label}"`);

  const A2 = 'Drink two litres of water';
  page.dialogAnswer = { accept: true, text: A2 };
  NAMES.push(A2);
  r = await press(A, '/rename|edit/i');
  await sleep(300);
  if (!r.error && !(await T(`!!__t.stored(${JSON.stringify(A2)})`))) {
    // No prompt(): an inline field or a dialog holding the old name.
    const f = await T(`(() => { const f = __t.fields().find((x) => x.value === ${JSON.stringify(A)}) || (document.activeElement?.matches('input, textarea') ? document.activeElement : null); if (!f) return false; f.focus(); f.select(); return true; })()`);
    if (f) {
      await page.type(A2); await page.key('Enter'); await sleep(300);
      if (!(await T(`!!__t.stored(${JSON.stringify(A2)})`))) {
        await T(`(() => { const d = __t.openDialog() || document.activeElement?.closest('form') || document.body; const b = __t.buttons(d).find((x) => /save|rename|ok|done|update/i.test(__t.label(x))); b?.click(); })()`);
        await sleep(300);
      }
    }
  }
  const renamed = await T(`!!__t.stored(${JSON.stringify(A2)}) && !__t.stored(${JSON.stringify(A)}) && !!__t.item(${JSON.stringify(A2)})`);
  step('rename', !r.error && renamed, r.error || `pressed "${r.label}"${page.dialogs.length ? '; dialogs: ' + page.dialogs.join(' / ') : ''}`);
  const keptTicks = await T(`(__t.stored(${JSON.stringify(A2)}) || '').includes('${dkey(0)}')`);
  step('rename keeps the history', keptTicks, '');

  await page.reload();
  const persisted = await T(`!!__t.item(${JSON.stringify(A2)}) && !!__t.item(${JSON.stringify(B)}) && (__t.stored(${JSON.stringify(A2)}) || '').includes('${dkey(0)}')`);
  step('reload keeps habits, name and ticks', persisted, '');

  const LONG = 'Practise Spanish vocabulary before breakfast, ten new words!';
  r = await add(LONG); step(`add a ${LONG.length}-character name`, r.startsWith('ok'), r);
  for (const w of [375, 1280]) {
    await page.size(w); await sleep(300);
    const m = await T(`(() => { const sw = document.documentElement.scrollWidth; const it = __t.item(${JSON.stringify(LONG)});
      const el = it && [...it.querySelectorAll('*')].find((e) => [...e.childNodes].some((n) => n.nodeType === 3 && n.textContent.includes('Practise')));
      const cs = el && getComputedStyle(el);
      return { sw, clipped: !!el && (el.scrollWidth > el.clientWidth + 1 || cs.textOverflow === 'ellipsis' && cs.overflow !== 'visible' && el.scrollWidth > el.clientWidth), rowRight: it ? Math.round(it.getBoundingClientRect().right) : null }; })()`);
    step(`long name at ${w}: no sideways scroll`, m.sw <= w + 1, `page ${m.sw} px wide, row right edge ${m.rowRight}`);
    step(`long name at ${w}: shown whole`, !m.clipped, m.clipped ? 'cut off or ellipsis' : '');
  }
  await page.size(1280);

  page.dialogAnswer = { accept: true, text: '' };
  for (const name of [A2, B, LONG]) {
    r = await press(name, '/delete|remove|trash/i');
    await sleep(300);
    const dlg = await T(`(() => { const d = __t.openDialog() || (__t.stored(${JSON.stringify(name)}) && __t.item(${JSON.stringify(name)})); if (!d) return null; const b = __t.buttons(d).find((x) => /delete|remove|yes|confirm/i.test(__t.label(x)) && __t.label(x) !== ${JSON.stringify(r.label || '')}); b?.click(); return b ? __t.label(b) : 'dialog without a confirm button'; })()`);
    await sleep(300);
    const gone = await T(`!__t.stored(${JSON.stringify(name)}) && !__t.item(${JSON.stringify(name)})`);
    step(`delete "${name.slice(0, 20)}"`, !r.error && gone, r.error || `pressed "${r.label}"${dlg ? `, then "${dlg}" in its dialog` : ''}`);
  }
  const emptyAgain = await T(`document.body.innerText`);
  step('empty state after deleting all', /no habits|nothing|first habit|get started|empty|add one|start/i.test(emptyAgain), '');
  await page.reload();
  step('still empty after reload', (await T(`__t.fields().length > 0 && !__t.item('Stretch')`)), '');
  step('no console errors during all of it', page.console.length === 0, page.console.join(' | '));
} catch (e) {
  step('script', false, String(e.message || e));
} finally {
  await page.close();
  const passed = steps.filter((s) => s.ok).length;
  console.log(`${passed} of ${steps.length} steps passed (${page.version})`);
  if (jsonOut) writeFileSync(jsonOut, JSON.stringify({ browser: page.version, steps }, null, 2));
}
