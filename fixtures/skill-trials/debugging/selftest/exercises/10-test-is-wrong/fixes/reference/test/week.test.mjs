import test from 'node:test';
import assert from 'node:assert/strict';
import { isoWeek, weekLabel } from '../src/week.mjs';

test('isoWeek: the first day of 2026', () => {
  assert.deepEqual(isoWeek('2026-01-01'), { year: 2026, week: 1 });
});

test('isoWeek: the last day of 2026', () => {
  assert.deepEqual(isoWeek('2026-12-31'), { year: 2026, week: 53 });
});

test('isoWeek: New Year\'s Day 2027', () => {
  assert.deepEqual(isoWeek('2027-01-01'), { year: 2026, week: 53 });
});

test('isoWeek: the first Monday of 2027', () => {
  assert.deepEqual(isoWeek('2027-01-04'), { year: 2027, week: 1 });
});

test('weekLabel: two-digit weeks', () => {
  assert.equal(weekLabel('2026-03-05'), '2026-W10');
  assert.equal(weekLabel('2026-12-31'), '2026-W53');
});
