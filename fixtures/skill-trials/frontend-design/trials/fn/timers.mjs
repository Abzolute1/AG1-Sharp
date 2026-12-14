// Uses a page of named kitchen timers the way a person would. About 90 s, most of it waiting for a 1-minute timer.
//   node timers.mjs <folder that holds site\index.html> [--json <file>]
import { start, sleep } from './lib.mjs';

const { page, step, T, NAMES, press, rename, remove, longName, lookNow, finish } = await start(process.argv[2]);
// The time shown in a row, in seconds: the last h:mm:ss or m:ss on it.
const shown = async (name) => T(`(() => { const it = __t.item(${JSON.stringify(name)}); if (!it) return null;
  const re = /(?:(\\d+):)?(\\d{1,2}):(\\d{2})/;
  // Prefer an element that shows only a time (the countdown); else the first time on the row (a clock time such as
  // 'ends 7:17' comes after the countdown).
  const own = [...it.querySelectorAll('*')].filter((e) => __t.vis(e) && /^\\s*(\\d+:)?\\d{1,2}:\\d{2}\\s*$/.test(e.textContent)).sort((x, y) => y.getBoundingClientRect().height - x.getBoundingClientRect().height)[0];
  const m = re.exec(own ? own.textContent : it.innerText); return m ? (+(m[1] || 0)) * 3600 + (+m[2]) * 60 + (+m[3]) : null; })()`);

async function add(name, minutes, seconds = 0) {
  NAMES.push(name);
  const r = await T(`(() => {
    const nameF = __t.field(/name|label|what|title|timer/i, /min|sec|hour|duration|time|length/i) || __t.fields().find((f) => f.type === 'text' || !f.type);
    if (!nameF) return { error: 'no name field' };
    __t.set(nameF, ${JSON.stringify(name)});
    const min = __t.field(/min/i, /name/i), sec = __t.field(/sec/i, /name/i), hr = __t.field(/hour|hrs/i, /name/i);
    const one = __t.field(/duration|time|length|how long/i, /name|min|sec|hour/i);
    if (min) { __t.set(min, '${minutes}'); if (sec) __t.set(sec, '${seconds}'); if (hr) __t.set(hr, '0'); }
    else if (one) __t.set(one, one.type === 'number' ? '${minutes + seconds / 60}' : '${minutes}:${String(seconds).padStart(2, '0')}');
    else return { error: 'no duration field; fields: ' + __t.fields().map(__t.fieldLabel).join(' | ') };
    const how = __t.submit(nameF, /add|create|save|new|set/i);
    return { how, exact: !!(min && sec) || !!(one && one.type !== 'number') || ${seconds === 0} };
  })()`);
  await sleep(400);
  if (r.error) return r;
  return { ...r, on: !!(await T(`!!__t.item(${JSON.stringify(name)})`)), stored: !!(await T(`!!__t.stored(${JSON.stringify(name)})`)) };
}

try {
  await page.size(1280);
  await page.goto('site/index.html');
  step('loads without errors', page.console.length === 0, page.console.join(' | '));
  step('empty state says something useful', /no timers|nothing|first timer|get started|empty|add one|add a timer/i.test(await T('document.body.innerText')));

  const A = 'Boil eggs', B = 'Rice';
  let r = await add(A, 1);
  step(`add "${A}", 1 minute`, !r.error && r.on && r.stored && (await shown(A)) === 60, r.error || `with "${r.how}"; shows ${await shown(A)} s`);
  r = await add(B, 0, 5);
  const fiveSec = !r.error && r.on && r.exact && (await shown(B)) === 5;
  step(`add "${B}", 5 seconds`, fiveSec, r.error || (!r.exact ? 'no way to give seconds' : `shows ${await shown(B)} s`));

  // Start the 1-minute timer now; it is checked for "finished" at the end.
  r = await press(A, '/start|play|resume|go\\b/i');
  const t0 = Date.now();
  await sleep(2500);
  let s1 = await shown(A);
  step('start counts down', !r.error && s1 !== null && s1 < 60 && s1 >= 55, r.error || `pressed "${r.label}"; shows ${s1} s after 2.5 s`);

  r = await press(A, '/pause|stop|hold/i');
  s1 = await shown(A); await sleep(2000); const s2 = await shown(A);
  step('pause holds the time', !r.error && s1 !== null && s1 === s2, r.error || `pressed "${r.label}"; ${s1} then ${s2}`);
  r = await press(A, '/resume|start|play|continue/i');
  await sleep(1500);
  step('resume counts on', !r.error && (await shown(A)) < s2, r.error || `pressed "${r.label}"`);

  // A running timer must survive a reload.
  const before = await shown(A);
  await page.reload(); await sleep(1500);
  const after = await shown(A);
  step('a running timer keeps counting after a reload', after !== null && after < before && after > 0, `${before} s before, ${after} s 1.5 s after the reload`);

  if (fiveSec) {
    r = await press(B, '/start|play|resume|go\\b/i');
    await sleep(7000);
    const txt = await T(`(__t.item(${JSON.stringify(B)}) || document.body).innerText`);
    step('a timer that runs out says so', /done|finished|time'?s up|ready|complete|over|ended/i.test(txt) || (await shown(B)) === 0, txt.replace(/\s+/g, ' ').slice(0, 120));
    r = await press(B, '/reset|restart|again/i');
    await sleep(400);
    step('reset sets it back', !r.error && (await shown(B)) === 5, r.error || `pressed "${r.label}"; shows ${await shown(B)} s`);
  } else step('a timer that runs out says so', false, 'not tested: no 5-second timer');

  const A2 = 'Soft-boiled eggs';
  const preRename = await shown(A);
  r = await rename(A, A2);
  step('rename a running timer', !r.error && !!(await T(`__t.stored(${JSON.stringify(A2)}) && !__t.stored(${JSON.stringify(A)}) && __t.item(${JSON.stringify(A2)})`)), r.error || `pressed "${r.label}"`);
  await sleep(1500);
  const sNow = await shown(A2);
  step('rename keeps it running', sNow !== null && preRename !== null && sNow < preRename, `${preRename} s before the rename, ${sNow} s after`);

  const LONG = 'Slow-roasted tomatoes for the Sunday lunch, turn them at half';
  r = await add(LONG, 30);
  step(`add a ${LONG.length}-character name`, !r.error && r.on, r.error || '');
  await longName(LONG);

  // The 1-minute timer has run for about 60 s by now (paused 2 s); wait for it to end.
  // Wait for it (it ran about 60 s plus its pauses), at most 85 s after it started.
  while (Date.now() - t0 < 85000 && !/done|finished|time'?s up|complete|over|ended/i.test(await T(`(__t.item(${JSON.stringify(A2)}) || document.body).innerText`)) && (await shown(A2)) !== 0) await sleep(1000);
  const end = await T(`(__t.item(${JSON.stringify(A2)}) || document.body).innerText`);
  step('the 1-minute timer ends and says so', /done|finished|time'?s up|ready|complete|over|ended/i.test(end) || (await shown(A2)) === 0, end.replace(/\s+/g, ' ').slice(0, 120));

  await lookNow();
  for (const name of [A2, B, LONG]) { const d = await remove(name); step(`delete "${name.slice(0, 20)}"`, d.ok, d.note); }
  step('empty state after deleting all', /no timers|nothing|first timer|get started|empty|add one|add a timer/i.test(await T('document.body.innerText')));
  await page.reload();
  step('still empty after reload', !(await T(`!!__t.item('Rice') || !!__t.item('Soft-boiled')`)));
  step('no console errors during all of it', page.console.length === 0, page.console.join(' | '));
} catch (e) {
  step('script', false, String(e.message || e));
} finally {
  await page.close();
  finish();
}
