// Prints each round-two run's failed function steps and its lookAll findings by check (empty page, filled page).
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
const runs = join(import.meta.dirname, '..', 'runs');
for (const id of ['fd-03-a', 'fd-03-b', 'fd-04-a', 'fd-04-b']) {
  const fn = JSON.parse(readFileSync(join(runs, id, 'function.json'), 'utf8'));
  console.log(`== ${id}: ${fn.passed} of ${fn.total}`);
  for (const s of fn.steps.filter((s) => !s.ok)) console.log(`   FAIL ${s.name}: ${s.note.slice(0, 160)}`);
  for (const k of ['empty', 'filled']) {
    const r = JSON.parse(readFileSync(join(runs, id, `lookall-${k}.json`), 'utf8'));
    if (typeof r.found === 'string') { console.log(`   look ${k}: nothing`); continue; }
    const c = {};
    for (const f of r.found) for (const p of [...f.problems, ...f.errors]) { const n = p.replace(/ \(\d+\)/, '').split(/[:(]/)[0].slice(0, 50); (c[n] ||= []).push(f.theme[0] + f.width); }
    console.log(`   look ${k}: ` + Object.entries(c).map(([n, v]) => `${n} [${v.join(' ')}]`).join('; '));
  }
}
