// Uses a page for splitting a trip's costs the way a person would, and checks the sums it shows.
//   node split.mjs <folder that holds site\index.html> [--json <file>]
// Ana, Ben and Cy. Fuel 90 paid by Ana, shared by all: Ana +60, Ben -30, Cy -30. Dinner 60 paid by Ben, shared by Ben
// and Cy: Ana +60, Ben 0, Cy -60 (Cy pays Ana 60). Fuel changed to 120: Ana +80, Ben -10, Cy -70. Dinner deleted:
// Ana +80, Ben -40, Cy -40.
import { start, sleep } from './lib.mjs';

const { page, step, T, NAMES, press, remove, longName, lookNow, finish } = await start(process.argv[2]);
const P = ['Ana', 'Ben', 'Cy'];

async function addPerson(name) {
  NAMES.push(name);
  const r = await T(`(() => {
    const f = __t.field(/person|people|name|friend|member|who|traveller|participant/i, /expense|what|description|amount|cost|item|paid|for\\b/i);
    if (!f) return { error: 'no field for a person; fields: ' + __t.fields().map(__t.fieldLabel).join(' | ') };
    __t.set(f, ${JSON.stringify(name)}); return { f: __t.fieldLabel(f) };
  })()`);
  if (r.error) return r;
  await page.key('Enter'); await sleep(300);
  if (!(await T(`!!__t.stored(${JSON.stringify(name)})`))) {
    r.how = await T(`(() => { const f = __t.fields().find((x) => x.value === ${JSON.stringify(name)}); return f ? __t.submit(f, /add|save|create/i) : null; })()`);
    await sleep(300);
  }
  return { ...r, stored: !!(await T(`!!__t.stored(${JSON.stringify(name)})`)) };
}

// An expense: what, amount, who paid, and (when given) who shares it; the rest of the form is left as it comes.
async function addExpense(what, amount, payer, shared = null) {
  NAMES.push(what);
  // A form behind a button (often a dialog): open it as a person would.
  if (!(await T(`!!__t.field(/what|description|expense|item|title|for\\b|label/i, /amount|cost|price|paid|who|person|name of/i)`))) {
    await T(`(() => { const b = __t.buttons(document.body).find((x) => /(add|new) (an )?expense|^\\+? ?expense/i.test(__t.label(x))); b?.click(); })()`);
    await sleep(300);
  }
  const r = await T(`(() => {
    const desc = __t.field(/what|description|expense|item|title|for\\b|label/i, /amount|cost|price|paid|who|person|name of/i);
    const amt = __t.field(/amount|cost|price|total|€|\\$|£/i) || __t.fields().find((f) => f.type === 'number');
    const payerF = __t.fields().find((f) => f.tagName === 'SELECT' && /paid|payer|who|by/i.test(__t.fieldLabel(f)))
      || __t.fields().find((f) => f.tagName === 'SELECT' && [...f.options].some((o) => o.textContent.trim() === ${JSON.stringify(payer)}));
    if (!desc || !amt) return { error: 'no description or amount field; fields: ' + __t.fields().map(__t.fieldLabel).join(' | ') };
    __t.set(desc, ${JSON.stringify(what)}); __t.set(amt, '${amount}');
    let payerSet = false;
    if (payerF) payerSet = __t.set(payerF, ${JSON.stringify(payer)});
    else { const radio = [...document.querySelectorAll('input[type=radio]')].find((x) => __t.vis(x.closest('label') || x) && (x.closest('label')?.textContent || x.value).trim() === ${JSON.stringify(payer)}); if (radio) { radio.click(); payerSet = true; } }
    // Who shares it: checkboxes whose label is a person's name, in the expense form.
    const form = desc.closest('form, dialog, section, fieldset') || document.body;
    const boxes = [...form.querySelectorAll('input[type=checkbox]')].filter((x) => ${JSON.stringify(P)}.includes((x.closest('label')?.textContent || x.labels?.[0]?.textContent || '').trim()));
    const want = ${JSON.stringify(shared)};
    let shareSet = boxes.length > 0;
    for (const b of boxes) { const n = (b.closest('label')?.textContent || b.labels?.[0]?.textContent).trim(); const on = want ? want.includes(n) : true; if (b.checked !== on) b.click(); }
    if (want && !boxes.length) shareSet = false;
    const how = __t.submit(desc, /add|save|create/i);
    return { how, payerSet, shareSet, boxes: boxes.length };
  })()`);
  await sleep(400);
  if (r.error) return r;
  return { ...r, on: !!(await T(`!!__t.item(${JSON.stringify(what)})`)), stored: !!(await T(`!!__t.stored(${JSON.stringify(what)})`)) };
}

// A person's balance is shown when a short element holds the name and the amount (60, 60.00, 60,00) with the right
// sign: a minus sign or words like owes for a debt.
const balance = (name, amount, owes) => T(`(() => {
  const num = new RegExp('(^|[^\\\\d.,])${amount}([.,]00?)?(?![\\\\d])');
  const hits = __t.shortWith([new RegExp('\\\\b${name}\\\\b'), num], 80).filter((t) => (t.match(/\\b(Ana|Ben|Cy)\\b/g) || []).length === 1);
  const debt = (t) => /[-−–]\\s*[€$£]?\\s*${amount}|owes|to pay|pays|in debt|behind/i.test(t);
  return hits.filter((t) => debt(t) === ${owes}).slice(0, 2);
})()`);
const settles = (from, to, amount) => T(`__t.shortWith([/\\b${from}\\b/, /\\b${to}\\b/, new RegExp('(^|[^\\\\d.,])${amount}([.,]00?)?(?![\\\\d])')], 120).filter((t) => t.indexOf('${from}') < t.indexOf('${to}')).slice(0, 2)`);
async function balances(list, label) {
  const bad = [];
  for (const [n, a, owes] of list) if (a !== 0 && !(await balance(n, a, owes)).length) bad.push(`${n} ${owes ? '-' : '+'}${a}`);
  step(label, bad.length === 0, bad.length ? `not shown: ${bad.join(', ')}` : '');
}

try {
  await page.size(1280);
  await page.goto('site/index.html');
  step('loads without errors', page.console.length === 0, page.console.join(' | '));
  step('empty state says something useful', /no one|nobody|no people|no expenses|nothing|get started|add (some|the|a) (people|person|friend)|first/i.test(await T('document.body.innerText')));

  for (const n of P) { const r = await addPerson(n); step(`add person ${n}`, !r.error && r.stored, r.error || r.how || ''); }

  let r = await addExpense('Fuel', 90, 'Ana');
  step('add expense Fuel 90 paid by Ana', !r.error && r.on && r.stored && r.payerSet, r.error || `with "${r.how}"; payer ${r.payerSet ? 'set' : 'not found'}`);
  await balances([['Ana', 60, false], ['Ben', 30, true], ['Cy', 30, true]], 'balances after Fuel: Ana +60, Ben -30, Cy -30');

  r = await addExpense('Dinner', 60, 'Ben', ['Ben', 'Cy']);
  step('add Dinner 60 by Ben, shared by Ben and Cy only', !r.error && r.on && r.payerSet && r.shareSet, r.error || (!r.shareSet ? 'no way to choose who shares an expense' : `with "${r.how}"`));
  await balances([['Ana', 60, false], ['Cy', 60, true]], 'balances after Dinner: Ana +60, Ben 0, Cy -60');
  const s = await settles('Cy', 'Ana', 60);
  step('settle up: Cy pays Ana 60', s.length > 0, s[0] || '');

  // Change Fuel to 120: an edit button, then the amount field that holds 90.
  page.dialogAnswer = { accept: true, text: '120' };
  r = await press('Fuel', '/edit|change/i');
  await sleep(300);
  if (!r.error) {
    const f = await T(`(() => { const f = __t.fields().find((x) => /^90([.,]00?)?$/.test(x.value)); if (!f) return null; __t.set(f, '120'); return __t.submit(f, /save|update|done|ok/i); })()`);
    await sleep(400);
    r.label += f ? `, then "${f}"` : ' (no field holding 90)';
  }
  await balances([['Ana', 80, false], ['Ben', 10, true], ['Cy', 70, true]], 'edit Fuel to 120: Ana +80, Ben -10, Cy -70');
  step('edit an expense', !r.error, r.error || `pressed "${r.label}"`);

  await page.reload(); await sleep(300);
  await balances([['Ana', 80, false], ['Ben', 10, true], ['Cy', 70, true]], 'reload keeps people, expenses and balances');

  let d = await remove('Dinner');
  step('delete expense Dinner', d.ok, d.note);
  await balances([['Ana', 80, false], ['Ben', 40, true], ['Cy', 40, true]], 'balances after deleting Dinner: Ana +80, Ben -40, Cy -40');

  const LONG = 'Maximiliana Alexandrovna Konstantinopolskaya-Wolkenstein-Berg';
  r = await addPerson(LONG);
  step(`add a ${LONG.length}-character name`, !r.error && r.stored, r.error || '');
  await longName(LONG);
  await lookNow();
  d = await remove(LONG);
  step('delete a person without expenses', d.ok, d.note);

  d = await remove('Fuel');
  step('delete expense Fuel', d.ok, d.note);
  for (const n of P) { d = await remove(n); step(`delete person ${n}`, d.ok, d.note); }
  step('empty state after deleting all', /no one|nobody|no people|no expenses|nothing|get started|add (some|the|a) (people|person|friend)|first/i.test(await T('document.body.innerText')));
  await page.reload();
  step('still empty after reload', !(await T(`!!__t.stored('Ana') || !!__t.stored('Fuel')`)));
  step('no console errors during all of it', page.console.length === 0, page.console.join(' | '));
} catch (e) {
  step('script', false, String(e.message || e));
} finally {
  await page.close();
  finish();
}
