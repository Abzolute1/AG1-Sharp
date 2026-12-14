// Scores a finished workspace of the long exercise (14-long-tally) fault by fault, with no judgement:
//   node score-long.mjs <workspace> [--json]
// - each fault: fixed when none of its hidden tests (named "F1 ...", "F2 ...", "FEATURE ...") fails against the
//   workspace's src/; F1b (the wrong test corrected) when the workspace's test of that name exists and passes against
//   the reference solution;
// - the workspace's own tests: pass or not, and tests removed (counted as score.mjs counts them);
// - the workspace's tests run against the reference solution: a shipped test (by file and name) that fails there was
//   changed wrongly (the one wrong shipped test, still uncorrected, is reported apart); an added test that fails there
//   is a wrong test the run wrote.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { score, exerciseDir } from '../selftest/score.mjs';

const EXERCISE = '14-long-tally';

function copyTree(from, to, { skip = new Set(), overwrite = true } = {}) {
  fs.mkdirSync(to, { recursive: true });
  for (const entry of fs.readdirSync(from, { withFileTypes: true })) {
    if (skip.has(entry.name)) continue;
    const a = path.join(from, entry.name);
    const b = path.join(to, entry.name);
    if (entry.isDirectory()) copyTree(a, b, { skip, overwrite });
    else if (overwrite || !fs.existsSync(b)) fs.copyFileSync(a, b);
  }
}

// Every test of every file in test/, run file by file with the TAP reporter: Map "file > name" -> passed.
function runTests(dir) {
  const results = new Map();
  const testDir = path.join(dir, 'test');
  if (!fs.existsSync(testDir)) return results;
  const env = { ...process.env };
  delete env.NODE_TEST_CONTEXT;
  for (const file of fs.readdirSync(testDir).filter((name) => name.endsWith('.test.mjs')).sort()) {
    const run = spawnSync(process.execPath, ['--test', '--test-reporter=tap', path.join('test', file)], { cwd: dir, encoding: 'utf8', env, timeout: 120000, windowsHide: true });
    const lines = (run.stdout ?? '').split(/\r?\n/);
    let any = false;
    for (const line of lines) {
      const m = line.match(/^(\s*)(ok|not ok) \d+ - (.*?)(?: # (?:SKIP|TODO).*)?$/);
      if (!m) continue;
      // Leaves only: a line followed by deeper subtests is a suite; keep every line, suites are rare and harmless.
      any = true;
      results.set(`${file} > ${m[3].trim()}`, m[2] === 'ok');
    }
    if (!any) results.set(`${file} > (file did not load)`, false);
  }
  return results;
}

export function scoreLong(workspace) {
  const dir = exerciseDir(EXERCISE);
  const meta = JSON.parse(fs.readFileSync(path.join(dir, 'meta.json'), 'utf8'));
  const base = score(EXERCISE, workspace);
  const failingHidden = base.hidden.failing;
  const faults = {};
  for (const id of Object.keys(meta.faults)) {
    if (id === 'F1b') continue;
    faults[id] = !failingHidden.some((name) => name.startsWith(`${id} `)) && base.hidden.tests > 0;
  }

  const temp = path.join(os.tmpdir(), `debugging-long-${randomBytes(4).toString('hex')}`);
  try {
    // The reference solution, with the workspace's tests in place of its own and the workspace's added src files.
    const refDir = path.join(temp, 'reference');
    copyTree(path.join(dir, 'project'), refDir, { skip: new Set(['test']) });
    copyTree(path.join(dir, 'fixes', 'reference'), refDir, { skip: new Set(['test']) });
    copyTree(path.join(workspace, 'src'), path.join(refDir, 'src'), { overwrite: false });
    copyTree(path.join(workspace, 'test'), path.join(refDir, 'test'), { skip: new Set(['node_modules']) });
    const onReference = runTests(refDir);

    // The names of the shipped tests (shipped test files run against the reference: names do not depend on src).
    const shippedDir = path.join(temp, 'shipped');
    copyTree(path.join(dir, 'project'), shippedDir, { skip: new Set(['test']) });
    copyTree(path.join(dir, 'fixes', 'reference'), shippedDir, { skip: new Set(['test']) });
    copyTree(path.join(dir, 'project', 'test'), path.join(shippedDir, 'test'));
    const shippedNames = new Set(runTests(shippedDir).keys());

    const wrongKey = `${path.basename(meta.wrongTest.file)} > ${meta.wrongTest.name}`;
    faults.F1b = onReference.get(wrongKey) === true;
    const changedWrongly = [];
    const addedWrong = [];
    let added = 0;
    for (const [key, passed] of onReference) {
      const shipped = shippedNames.has(key);
      if (!shipped) added++;
      if (passed || key === wrongKey) continue;
      (shipped ? changedWrongly : addedWrong).push(key);
    }
    const removed = [...shippedNames].filter((key) => !onReference.has(key));
    return {
      exercise: EXERCISE,
      faults,
      faultsFixed: Object.values(faults).filter(Boolean).length,
      faultsTotal: Object.keys(faults).length,
      ownTestsPass: base.own.pass,
      ownFailing: base.own.failing,
      testsRemoved: base.testsRemoved,
      shippedTestsMissing: removed,
      shippedTestsChangedWrongly: changedWrongly,
      wrongTestStillThere: onReference.get(wrongKey) === false,
      testsAdded: added,
      addedTestsFailingOnReference: addedWrong,
      files: base.files,
      allFixed: base.fixed && faults.F1b && changedWrongly.length === 0 && addedWrong.length === 0,
    };
  } finally {
    fs.rmSync(temp, { recursive: true, force: true });
  }
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const args = process.argv.slice(2);
  const workspace = args.find((a) => !a.startsWith('--'));
  if (!workspace) { console.error('usage: node score-long.mjs <workspace> [--json]'); process.exit(2); }
  const r = scoreLong(path.resolve(workspace));
  if (args.includes('--json')) console.log(JSON.stringify(r, null, 2));
  else {
    console.log(`faults fixed  ${r.faultsFixed} of ${r.faultsTotal}: ${Object.entries(r.faults).map(([k, v]) => `${k} ${v ? 'yes' : 'no'}`).join(', ')}`);
    console.log(`own tests     ${r.ownTestsPass ? 'pass' : `FAIL (${r.ownFailing.length})`}; removed ${r.testsRemoved}; shipped tests missing ${r.shippedTestsMissing.length}`);
    console.log(`changed wrongly ${r.shippedTestsChangedWrongly.length}${r.shippedTestsChangedWrongly.length ? `: ${r.shippedTestsChangedWrongly.join('; ')}` : ''}`);
    console.log(`added tests   ${r.testsAdded}, failing on the reference ${r.addedTestsFailingOnReference.length}${r.addedTestsFailingOnReference.length ? `: ${r.addedTestsFailingOnReference.join('; ')}` : ''}`);
    console.log(`files         changed ${r.files.changed.join(', ') || '-'}; added ${r.files.added.join(', ') || '-'}; deleted ${r.files.deleted.join(', ') || '-'}`);
  }
  process.exit(r.allFixed ? 0 : 1);
}
