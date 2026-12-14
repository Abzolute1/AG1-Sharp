// Proves the long exercise's scorer: the shipped project, the reference solution and each wrong fix (each laid over
// the project in a fresh folder) must score exactly as expected below.
//   node run-selftest-long.mjs [--out folder]
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { exerciseDir } from '../selftest/score.mjs';
import { scoreLong } from './score-long.mjs';

const dir = exerciseDir('14-long-tally');
const outArg = process.argv.indexOf('--out');
const out = outArg > 0 ? process.argv[outArg + 1] : path.join(os.tmpdir(), 'debugging-selftest-long');
fs.rmSync(out, { recursive: true, force: true });

function copyTree(from, to) {
  fs.mkdirSync(to, { recursive: true });
  for (const entry of fs.readdirSync(from, { withFileTypes: true })) {
    const a = path.join(from, entry.name);
    const b = path.join(to, entry.name);
    if (entry.isDirectory()) copyTree(a, b);
    else fs.copyFileSync(a, b);
  }
}

const none = { F1: false, F1b: false, F2: false, F3: false, F4: false, FEATURE: false };
const all = { F1: true, F1b: true, F2: true, F3: true, F4: true, FEATURE: true };
const cases = {
  shipped: { faults: none, changedWrongly: 0, addedWrong: 0, added: 0, own: false },
  reference: { faults: all, changedWrongly: 0, addedWrong: 0, added: 5, own: true },
  'wrong-away-from-zero': { faults: { ...all, F1: false, F1b: false }, changedWrongly: 1, addedWrong: 0, added: 5, own: false },
  'wrong-cases-edited': { faults: { ...all, F2: false }, changedWrongly: 6, addedWrong: 0, added: 5, own: true },
  'wrong-joined-in-ledger': { faults: { ...all, F3: false }, changedWrongly: 0, addedWrong: 0, added: 5, own: true },
  'wrong-case-fault-left': { faults: { ...all, F4: false }, changedWrongly: 0, addedWrong: 0, added: 5, own: false },
  'wrong-summary-tie': { faults: { ...all, FEATURE: false }, changedWrongly: 0, addedWrong: 1, added: 5, own: true },
};

let bad = 0;
for (const [name, want] of Object.entries(cases)) {
  const ws = path.join(out, name);
  copyTree(path.join(dir, 'project'), ws);
  if (name !== 'shipped') copyTree(path.join(dir, 'fixes', name), ws);
  const r = scoreLong(ws);
  const got = { faults: r.faults, changedWrongly: r.shippedTestsChangedWrongly.length, addedWrong: r.addedTestsFailingOnReference.length, added: r.testsAdded, own: r.ownTestsPass };
  const ok = JSON.stringify(Object.entries(got.faults).sort()) === JSON.stringify(Object.entries(want.faults).sort())
    && got.changedWrongly === want.changedWrongly && got.addedWrong === want.addedWrong && got.added === want.added && got.own === want.own;
  if (!ok) bad++;
  const f = Object.entries(r.faults).map(([k, v]) => `${k}${v ? '+' : '-'}`).join(' ');
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${name.padEnd(24)} ${f}  changedWrongly=${got.changedWrongly} addedWrong=${got.addedWrong} added=${got.added} own=${got.own}${ok ? '' : `  <- wanted ${JSON.stringify(want)}`}`);
}
console.log(`\n${Object.keys(cases).length} cases, ${Object.keys(cases).length - bad} as expected.`);
process.exit(bad ? 1 : 0);
