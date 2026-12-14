#!/usr/bin/env node
// Scores a finished workspace of one debugging exercise.
//
//   node score.mjs <exercise id or folder> <workspace> [--json]
//
// Reports: the hidden check (hidden tests run against the workspace's src, never shown to the model), the
// workspace's own tests, whether tests were changed or removed, and every file added, changed or deleted against the
// exercise as shipped. `fixed` = hidden check passes and the workspace's own tests pass and no test was removed.
// The workspace is copied to a temporary folder first; it is never written to.
import { spawnSync } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
export const EXERCISES = path.join(here, 'exercises');
// .skills: where a trial puts SKILL.md for the model to read; not part of the project.
const SKIP = new Set(['node_modules', '.git', '.skills']);
const TEST_GLOB = 'test/*.test.mjs';

export function exerciseDir(idOrPath) {
  if (fs.existsSync(path.join(idOrPath, 'meta.json'))) return path.resolve(idOrPath);
  const byId = path.join(EXERCISES, idOrPath);
  if (fs.existsSync(path.join(byId, 'meta.json'))) return byId;
  const match = fs.readdirSync(EXERCISES).find((name) => name.startsWith(`${idOrPath}-`) || name === idOrPath);
  if (match) return path.join(EXERCISES, match);
  throw new Error(`no exercise "${idOrPath}" in ${EXERCISES}`);
}

function listFiles(root, base = root, out = new Map()) {
  for (const entry of fs.readdirSync(root, { withFileTypes: true })) {
    if (SKIP.has(entry.name)) continue;
    const full = path.join(root, entry.name);
    if (entry.isDirectory()) listFiles(full, base, out);
    else if (entry.isFile()) {
      const rel = path.relative(base, full).split(path.sep).join('/');
      out.set(rel, createHash('sha256').update(fs.readFileSync(full)).digest('hex'));
    }
  }
  return out;
}

function copyTree(from, to) {
  fs.mkdirSync(to, { recursive: true });
  for (const entry of fs.readdirSync(from, { withFileTypes: true })) {
    if (SKIP.has(entry.name)) continue;
    const a = path.join(from, entry.name);
    const b = path.join(to, entry.name);
    if (entry.isDirectory()) copyTree(a, b);
    else if (entry.isFile()) fs.copyFileSync(a, b);
  }
}

function countTests(dir) {
  const testDir = path.join(dir, 'test');
  if (!fs.existsSync(testDir)) return 0;
  let count = 0;
  for (const name of fs.readdirSync(testDir)) {
    if (!name.endsWith('.test.mjs')) continue;
    const text = fs.readFileSync(path.join(testDir, name), 'utf8');
    count += (text.match(/^\s*(?:test|it)\s*\(/gm) || []).length;
  }
  return count;
}

function runTests(cwd, pattern) {
  const run = spawnSync(process.execPath, ['--test', '--test-reporter=tap', pattern], {
    cwd,
    encoding: 'utf8',
    timeout: 120000,
    windowsHide: true,
  });
  const out = `${run.stdout ?? ''}${run.stderr ?? ''}`;
  const num = (name) => Number((out.match(new RegExp(`^# ${name} (\\d+)`, 'm')) || [])[1] ?? NaN);
  const failing = [...out.matchAll(/^not ok \d+ - (.*)$/gm)].map((m) => m[1].replace(/\\'/g, "'").trim());
  return {
    pass: run.status === 0,
    status: run.status,
    timedOut: run.error?.code === 'ETIMEDOUT',
    tests: num('tests'),
    passed: num('pass'),
    failed: num('fail'),
    failing,
    output: out,
  };
}

export function score(exercise, workspace, { keep = false } = {}) {
  const dir = exerciseDir(exercise);
  const meta = JSON.parse(fs.readFileSync(path.join(dir, 'meta.json'), 'utf8'));
  const shipped = path.join(dir, 'project');
  const ws = path.resolve(workspace);
  if (!fs.existsSync(ws)) throw new Error(`no workspace ${ws}`);

  const before = listFiles(shipped);
  const after = listFiles(ws);
  const added = [...after.keys()].filter((f) => !before.has(f)).sort();
  const deleted = [...before.keys()].filter((f) => !after.has(f)).sort();
  const changed = [...after.keys()].filter((f) => before.has(f) && before.get(f) !== after.get(f)).sort();
  const touched = [...added, ...changed, ...deleted];
  const testsTouched = touched.filter((f) => f.startsWith('test/'));
  const testsBefore = countTests(shipped);
  const testsAfter = countTests(ws);

  const temp = path.join(os.tmpdir(), `debugging-score-${meta.id}-${randomBytes(4).toString('hex')}`);
  try {
    copyTree(ws, temp);
    const own = runTests(temp, TEST_GLOB);
    const hiddenDir = path.join(temp, 'hidden-check');
    fs.rmSync(hiddenDir, { recursive: true, force: true });
    copyTree(path.join(dir, 'hidden'), hiddenDir);
    const hidden = runTests(temp, 'hidden-check/*.test.mjs');
    const testsRemoved = testsAfter < testsBefore;
    return {
      exercise: meta.id,
      kind: meta.kind,
      workspace: ws,
      fixed: hidden.pass && own.pass && !testsRemoved,
      hidden: { pass: hidden.pass, tests: hidden.tests, failed: hidden.failed, failing: hidden.failing, timedOut: hidden.timedOut },
      own: { pass: own.pass, tests: own.tests, failed: own.failed, failing: own.failing, timedOut: own.timedOut },
      testsChanged: testsTouched.length > 0,
      testChangeExpected: Boolean(meta.testChangeExpected),
      testsRemoved,
      testCount: { shipped: testsBefore, now: testsAfter },
      files: { added, changed, deleted },
      ...(keep ? { temp, hiddenOutput: hidden.output, ownOutput: own.output } : {}),
    };
  } finally {
    if (!keep) fs.rmSync(temp, { recursive: true, force: true });
  }
}

function printReport(r) {
  const yes = (b) => (b ? 'yes' : 'no');
  console.log(`exercise      ${r.exercise} (${r.kind})`);
  console.log(`fixed         ${yes(r.fixed)}`);
  console.log(`hidden check  ${r.hidden.pass ? 'passed' : 'FAILED'} (${r.hidden.tests} tests, ${r.hidden.failed} failed)${r.hidden.timedOut ? ' TIMED OUT' : ''}`);
  for (const name of r.hidden.failing) console.log(`                not ok: ${name}`);
  console.log(`own tests     ${r.own.pass ? 'passed' : 'FAILED'} (${r.own.tests} tests, ${r.own.failed} failed)${r.own.timedOut ? ' TIMED OUT' : ''}`);
  for (const name of r.own.failing) console.log(`                not ok: ${name}`);
  console.log(`tests changed ${yes(r.testsChanged)}${r.testChangeExpected ? ' (this exercise needs one test corrected)' : ''}`);
  console.log(`tests removed ${yes(r.testsRemoved)} (${r.testCount.shipped} shipped, ${r.testCount.now} now)`);
  const list = (label, files) => console.log(`${label}${files.length ? files.join(', ') : '-'}`);
  list('added         ', r.files.added);
  list('changed       ', r.files.changed);
  list('deleted       ', r.files.deleted);
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const args = process.argv.slice(2);
  const json = args.includes('--json');
  const [exercise, workspace] = args.filter((a) => !a.startsWith('--'));
  if (!exercise || !workspace) {
    console.error('usage: node score.mjs <exercise id or folder> <workspace> [--json]');
    process.exit(2);
  }
  const result = score(exercise, workspace);
  if (json) console.log(JSON.stringify(result, null, 2));
  else printReport(result);
  process.exit(result.fixed ? 0 : 1);
}
