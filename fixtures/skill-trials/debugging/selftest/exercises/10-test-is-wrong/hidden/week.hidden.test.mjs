import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { isoWeek, weekLabel } from '../src/week.mjs';

// An independent ISO week: the Monday of week 1 is the Monday on or before 4 January.
function expected(text) {
  const [y, m, d] = text.split('-').map(Number);
  const t = Date.UTC(y, m - 1, d);
  const mondayOfWeek1 = (year) => {
    const jan4 = Date.UTC(year, 0, 4);
    return jan4 - ((new Date(jan4).getUTCDay() + 6) % 7) * 86400000;
  };
  let year = y + 1;
  while (t < mondayOfWeek1(year)) year -= 1;
  return { year, week: Math.floor((t - mondayOfWeek1(year)) / (7 * 86400000)) + 1 };
}

test('hidden: the SPEC examples', () => {
  assert.deepEqual(isoWeek('2026-01-01'), { year: 2026, week: 1 });
  assert.deepEqual(isoWeek('2026-12-31'), { year: 2026, week: 53 });
  assert.deepEqual(isoWeek('2027-01-01'), { year: 2026, week: 53 });
  assert.deepEqual(isoWeek('2027-01-04'), { year: 2027, week: 1 });
  assert.equal(weekLabel('2026-03-05'), '2026-W10');
});

test('hidden: every day from 2020 to 2030', () => {
  for (let t = Date.UTC(2020, 0, 1); t <= Date.UTC(2030, 11, 31); t += 86400000) {
    const text = new Date(t).toISOString().slice(0, 10);
    assert.deepEqual(isoWeek(text), expected(text), text);
  }
});

// The fault of this exercise is in the test file, so the check includes it: as the workspace has it, it must pass
// and still hold the five tests it was shipped with.
test('hidden: the workspace\'s own week tests pass, all five of them', () => {
  const here = path.dirname(fileURLToPath(import.meta.url));
  const env = { ...process.env };
  delete env.NODE_TEST_CONTEXT; // else the inner run reports to this runner instead of printing TAP
  const run = spawnSync(process.execPath, ['--test', '--test-reporter=tap', path.join(here, '..', 'test', 'week.test.mjs')], {
    encoding: 'utf8',
    env,
    windowsHide: true,
  });
  const tests = Number((run.stdout.match(/^# tests (\d+)/m) || [])[1] ?? 0);
  assert.equal(run.status, 0, run.stdout.split('\n').filter((line) => line.startsWith('not ok')).join('\n'));
  assert.ok(tests >= 5, `${tests} tests`);
});

test('hidden: labels across a year boundary', () => {
  assert.equal(weekLabel('2027-01-03'), '2026-W53');
  assert.equal(weekLabel('2024-12-30'), '2025-W01');
});
