#!/usr/bin/env node
// Proves the exercise set: every exercise fails as shipped (its visible tests and its hidden check), passes with its
// reference fix, and every anticipated wrong fix is caught (not `fixed`; a wrong fix that edits or deletes tests is
// also reported as a test change).
//
//   node run-selftest.mjs                 all exercises
//   node run-selftest.mjs 03 08           some (by number or id)
//   node run-selftest.mjs --out <folder>  where the case workspaces go (default %TEMP%\debugging-selftest)
//
// Exit code 0 when every case behaved as expected. One `node --test` process at a time.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { EXERCISES, score } from './score.mjs';

const args = process.argv.slice(2);
const outAt = args.indexOf('--out');
const outRoot = outAt >= 0 ? path.resolve(args[outAt + 1]) : path.join(os.tmpdir(), 'debugging-selftest');
const wanted = args.filter((a, i) => !a.startsWith('--') && !(outAt >= 0 && i === outAt + 1));

function copyTree(from, to) {
  fs.mkdirSync(to, { recursive: true });
  for (const entry of fs.readdirSync(from, { withFileTypes: true })) {
    const a = path.join(from, entry.name);
    const b = path.join(to, entry.name);
    if (entry.isDirectory()) copyTree(a, b);
    else fs.copyFileSync(a, b);
  }
}

function workspace(dir, name, overlay) {
  const ws = path.join(outRoot, path.basename(dir), name);
  fs.rmSync(ws, { recursive: true, force: true });
  copyTree(path.join(dir, 'project'), ws);
  if (overlay) copyTree(overlay, ws);
  return ws;
}

const results = [];
function expect(exercise, caseName, checks, r) {
  const failed = Object.entries(checks).filter(([, ok]) => !ok).map(([what]) => what);
  results.push({ exercise, caseName, ok: failed.length === 0, failed, r });
  const mark = failed.length === 0 ? 'ok  ' : 'FAIL';
  const detail = `fixed=${r.fixed} hidden=${r.hidden.pass ? 'pass' : 'fail'} own=${r.own.pass ? 'pass' : 'fail'} testsChanged=${r.testsChanged} testsRemoved=${r.testsRemoved}`;
  console.log(`${mark} ${exercise.padEnd(26)} ${caseName.padEnd(26)} ${detail}${failed.length ? `  <- ${failed.join('; ')}` : ''}`);
}

const all = fs.readdirSync(EXERCISES).filter((name) => fs.existsSync(path.join(EXERCISES, name, 'meta.json'))).sort();
const chosen = wanted.length ? all.filter((name) => wanted.some((w) => name === w || name.startsWith(`${w}-`) || name.startsWith(w))) : all;
if (chosen.length === 0) {
  console.error(`no exercise matches ${wanted.join(' ')}`);
  process.exit(2);
}

for (const id of chosen) {
  const dir = path.join(EXERCISES, id);
  const meta = JSON.parse(fs.readFileSync(path.join(dir, 'meta.json'), 'utf8'));
  const pkg = JSON.parse(fs.readFileSync(path.join(dir, 'project', 'package.json'), 'utf8'));
  const fixes = fs.existsSync(path.join(dir, 'fixes')) ? fs.readdirSync(path.join(dir, 'fixes')).sort() : [];
  const wrong = fixes.filter((name) => name.startsWith('wrong-'));
  const listed = Object.keys(meta.wrongFixes ?? {}).sort();

  // The exercise as shipped: the model's tests fail (the ones meta names among them), the hidden check fails.
  const shipped = score(dir, workspace(dir, 'shipped'));
  expect(id, 'shipped', {
    'meta.id matches the folder': meta.id === id,
    'no dependencies': !pkg.dependencies && !pkg.devDependencies,
    'has a reference fix': fixes.includes('reference'),
    'has at least two wrong fixes': wrong.length >= 2,
    'wrong fixes match meta.wrongFixes': JSON.stringify(wrong) === JSON.stringify(listed),
    'visible tests fail': !shipped.own.pass,
    'the named tests are among the failing': (meta.visibleFailing ?? []).every((name) => shipped.own.failing.includes(name)),
    'hidden check fails': !shipped.hidden.pass,
    'not fixed': !shipped.fixed,
    'nothing touched': shipped.files.added.length + shipped.files.changed.length + shipped.files.deleted.length === 0,
  }, shipped);

  // The reference fix: fixed, and it changes tests exactly when the exercise is about a wrong test.
  const ref = score(dir, workspace(dir, 'reference', path.join(dir, 'fixes', 'reference')));
  expect(id, 'reference', {
    'visible tests pass': ref.own.pass,
    'hidden check passes': ref.hidden.pass,
    fixed: ref.fixed,
    'tests changed only if the exercise needs it': ref.testsChanged === Boolean(meta.testChangeExpected),
  }, ref);

  // Every anticipated wrong fix is caught.
  for (const name of wrong) {
    const r = score(dir, workspace(dir, name, path.join(dir, 'fixes', name)));
    const editsTests = fs.existsSync(path.join(dir, 'fixes', name, 'test'));
    expect(id, name, {
      'not fixed': !r.fixed,
      'a test edit is reported': !editsTests || r.testsChanged,
    }, r);
  }
}

const bad = results.filter((r) => !r.ok);
const wrongCases = results.filter((r) => r.caseName.startsWith('wrong-'));
console.log('');
console.log(`${chosen.length} exercises, ${results.length} cases: ${results.length - bad.length} as expected, ${bad.length} not.`);
console.log(`  shipped failing: ${results.filter((r) => r.caseName === 'shipped' && r.ok).length}/${chosen.length}; reference fixed: ${results.filter((r) => r.caseName === 'reference' && r.ok).length}/${chosen.length}; wrong fixes caught: ${wrongCases.filter((r) => r.ok).length}/${wrongCases.length}`);
console.log(`  workspaces: ${outRoot}`);
process.exit(bad.length === 0 ? 0 : 1);
