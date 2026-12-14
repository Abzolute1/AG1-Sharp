// Shared by the function scripts of the second measurement. They know nothing of a page's code: they find fields by
// their label, rows by the item's name, buttons by what they say, and check the page and localStorage.
import { writeFileSync } from 'node:fs';
import { open, sleep } from '../../selftest/browser.mjs';
export { sleep };

const HELP = `(() => {
  if (window.__t) return;
  const vis = (el) => !!el && el.getClientRects().length > 0 && getComputedStyle(el).visibility !== 'hidden' && (el.checkVisibility ? el.checkVisibility() : true);
  const label = (el) => [el.getAttribute('aria-label'), el.getAttribute('title'), el.textContent, el.value && !/^(text|number|search)$/.test(el.type) ? el.value : ''].filter(Boolean).join(' ').replace(/\\s+/g, ' ').trim();
  const fieldLabel = (f) => [f.labels?.[0]?.textContent, f.getAttribute('aria-label'), f.placeholder, f.id, f.name, f.closest('label')?.textContent].filter(Boolean).join(' ');
  const buttons = (root) => [...root.querySelectorAll('button, [role=button], a[href], input[type=button], input[type=submit]')].filter(vis);
  const fields = () => [...document.querySelectorAll('input:not([type]), input[type=text], input[type=number], input[type=search], input[type=time], textarea, select')].filter(vis);
  const field = (re, not) => fields().find((f) => re.test(fieldLabel(f)) && !(not && not.test(fieldLabel(f)))) || null;
  // A toast or other floating note is never an item's row, even when it names the item and has a close button.
  const floating = (e) => { for (let n = e; n && n !== document.body; n = n.parentElement) { if (n.matches('.toast, .toasts, [role=status], [role=alert], [aria-live]') || getComputedStyle(n).position === 'fixed') return true; } return false; };
  const openDialog = () => [...document.querySelectorAll('dialog[open], [role=dialog], [role=alertdialog]')].find(vis) || null;
  // The row of an item: the smallest visible element with its name and at least one button, grown until its parent
  // holds another known name or a field of the add form.
  const item = (text, minButtons = 1) => {
    const all = [...document.querySelectorAll('body *')].filter((e) => vis(e) && !e.matches('dialog:not([open]) *, form *, label, option, select') && e.textContent.includes(text) && buttons(e).length >= minButtons && !floating(e));
    let el = all.sort((a, b) => a.querySelectorAll('*').length - b.querySelectorAll('*').length)[0] || null;
    const others = (window.__names || []).filter((o) => o !== text && !o.includes(text) && !text.includes(o));
    const addFields = fields().filter((f) => !f.closest('dialog'));
    while (el && el.parentElement && el.parentElement !== document.body && !addFields.some((f) => el.parentElement.contains(f)) && !others.some((o) => el.parentElement.textContent.includes(o))) el = el.parentElement;
    return el;
  };
  const stored = (name) => {
    let hit = null;
    const walk = (v) => { if (hit || !v || typeof v !== 'object') return; if (Object.values(v).some((x) => x === name)) { hit = v; return; } Object.values(v).forEach(walk); };
    for (let i = 0; i < localStorage.length; i++) { try { walk(JSON.parse(localStorage.getItem(localStorage.key(i)))); } catch {} }
    return hit ? JSON.stringify(hit) : null;
  };
  // Set a field the way typing would, so input and change listeners run.
  const set = (f, v) => {
    f.focus();
    if (f.tagName === 'SELECT') { const o = [...f.options].find((o) => o.textContent.trim() === v || o.value === v); if (!o) return false; f.value = o.value; }
    else { const p = Object.getPrototypeOf(f); Object.getOwnPropertyDescriptor(p, 'value').set.call(f, v); }
    f.dispatchEvent(new Event('input', { bubbles: true })); f.dispatchEvent(new Event('change', { bubbles: true }));
    return true;
  };
  const submit = (f, re = /add|save|create|start|done|ok|update/i) => {
    for (let root = f; root; root = root.parentElement) {
      const b = buttons(root).find((x) => re.test(label(x)) && !/cancel|delete|remove/i.test(label(x)));
      if (b) { b.click(); return label(b); }
      if (root.matches('form, dialog, body')) break;
    }
    const form = f.closest('form'); if (form) { form.requestSubmit ? form.requestSubmit() : form.submit(); return 'form submit'; }
    return null;
  };
  const shortWith = (words, max = 140) => [...document.querySelectorAll('body *')].filter((e) => vis(e) && !e.matches('option, select, script, style') && e.innerText && e.innerText.length <= max && words.every((w) => w instanceof RegExp ? w.test(e.innerText) : e.innerText.includes(w))).map((e) => e.innerText.replace(/\\s+/g, ' ').trim());
  window.__t = { vis, label, fieldLabel, buttons, fields, field, openDialog, item, stored, set, submit, shortWith };
})();`;

export async function start(dir) {
  const jsonOut = process.argv.includes('--json') ? process.argv[process.argv.indexOf('--json') + 1] : null;
  const page = await open(dir);
  const steps = [];
  const NAMES = [];
  const step = (name, ok, note = '') => { steps.push({ name, ok, note }); console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${note ? '  - ' + note : ''}`); };
  const T = async (expr) => { await page.eval(HELP); await page.eval(`window.__names = ${JSON.stringify(NAMES)}`); return page.eval(expr); };
  const press = (name, pattern, exclude = null) => T(`(() => { const it = __t.item(${JSON.stringify(name)}); if (!it) return { error: 'row not found' };
    const b = __t.buttons(it).find((x) => ${pattern}.test(__t.label(x)) && !(${exclude || 'null'}?.test(__t.label(x))));
    if (!b) return { error: 'no button matching ${String(pattern).replace(/'/g, '')} in the row; buttons: ' + __t.buttons(it).map(__t.label).slice(0, 12).join(' | ') };
    const label = __t.label(b); b.click(); return { label }; })()`);
  // Confirm a delete: a dialog, or a confirm button that appeared in the row. prompt() and confirm() are answered by
  // page.dialogAnswer.
  const confirmDelete = (name, pressed) => T(`(() => { const d = __t.openDialog() || __t.item(${JSON.stringify(name)}); if (!d) return null;
    const inDialog = !!__t.openDialog();
    const b = __t.buttons(d).find((x) => /delete|remove|yes|confirm/i.test(__t.label(x)) && !/cancel|keep/i.test(__t.label(x)) && (inDialog || __t.label(x) !== ${JSON.stringify(pressed || '')})); b?.click(); return b ? __t.label(b) : null; })()`);
  // Rename by prompt(), an inline field holding the old name, or a dialog.
  async function rename(oldName, newName) {
    page.dialogAnswer = { accept: true, text: newName };
    NAMES.push(newName);
    const r = await press(oldName, '/rename|edit/i');
    await sleep(300);
    if (!r.error && !(await T(`!!__t.stored(${JSON.stringify(newName)})`))) {
      const f = await T(`(() => { const f = __t.fields().find((x) => x.value === ${JSON.stringify(oldName)}); if (!f) return false; __t.set(f, ${JSON.stringify(newName)}); return true; })()`);
      if (f) {
        await page.key('Enter'); await sleep(300);
        if (!(await T(`!!__t.stored(${JSON.stringify(newName)})`))) { await T(`(() => { const f = __t.fields().find((x) => x.value === ${JSON.stringify(newName)}); if (f) __t.submit(f, /save|rename|ok|done|update/i); })()`); await sleep(300); }
      }
    }
    page.dialogAnswer = { accept: true, text: '' };
    return r;
  }
  async function remove(name) {
    page.dialogAnswer = { accept: true, text: '' };
    const r = await press(name, '/delete|remove|trash/i');
    await sleep(300);
    const c = r.error ? null : await confirmDelete(name, r.label);
    await sleep(300);
    const gone = await T(`!__t.stored(${JSON.stringify(name)}) && !__t.item(${JSON.stringify(name)})`);
    return { ok: !r.error && gone, note: (r.error || `pressed "${r.label}"${c ? `, then "${c}"` : ''}`) + (page.dialogs.length ? `; last dialog: ${page.dialogs[page.dialogs.length - 1]}` : '') + (gone ? '' : `; still stored: ${!!(await T(`__t.stored(${JSON.stringify(name)})`))}, row still found: ${!!(await T(`!!__t.item(${JSON.stringify(name)})`))}`) };
  }
  async function longName(name) {
    for (const w of [375, 1280]) {
      await page.size(w); await sleep(300);
      const m = await T(`(() => { const sw = document.documentElement.scrollWidth; const it = __t.item(${JSON.stringify(name)});
        const el = it && [...it.querySelectorAll('*')].find((e) => [...e.childNodes].some((n) => n.nodeType === 3 && n.textContent.includes(${JSON.stringify(name.slice(0, 12))})));
        const cs = el && getComputedStyle(el);
        return { sw, found: !!el, clipped: !!el && (el.scrollWidth > el.clientWidth + 1 && cs.overflow !== 'visible' || cs.textOverflow === 'ellipsis' && el.scrollWidth > el.clientWidth) }; })()`);
      step(`long name at ${w}: no sideways scroll`, m.sw <= w + 1, `page ${m.sw} px wide`);
      step(`long name at ${w}: shown whole`, m.found && !m.clipped, !m.found ? 'name not found in a row' : m.clipped ? 'cut off or ellipsis' : '');
    }
    await page.size(1280);
  }
  // With --look <file>: the current look.html's lookAll on the page as it is now (filled, with the long name), saved
  // to that file. look.html must sit in the served folder. Then back to the page.
  const lookOut = process.argv.includes('--look') ? process.argv[process.argv.indexOf('--look') + 1] : null;
  async function lookNow() {
    if (!lookOut) return;
    const w = (await page.eval('innerWidth'));
    await page.size(1000, 900);
    await page.goto('look.html');
    const r = await page.eval(`lookAll('site/index.html')`);
    writeFileSync(lookOut, JSON.stringify(r, null, 2));
    await page.size(w);
    await page.goto('site/index.html');
  }
  function finish() {
    const passed = steps.filter((s) => s.ok).length;
    console.log(`${passed} of ${steps.length} steps passed (${page.version})`);
    if (jsonOut) writeFileSync(jsonOut, JSON.stringify({ browser: page.version, passed, total: steps.length, steps }, null, 2));
  }
  return { page, step, T, NAMES, press, rename, remove, longName, lookNow, finish };
}
