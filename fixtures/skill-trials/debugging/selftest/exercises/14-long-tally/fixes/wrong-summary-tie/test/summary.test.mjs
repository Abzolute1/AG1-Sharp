import test from 'node:test';
import assert from 'node:assert/strict';
import { monthlySummary, summaryText } from '../src/summary.mjs';

const e = (date, category, cents) => ({ date, payee: 'x', category, cents });

test('monthlySummary: months ascending, counts and totals', () => {
  const got = monthlySummary([e('2026-03-02', 'Office', 100), e('2026-02-10', 'Travel', 50), e('2026-03-05', 'travel', 30)]);
  assert.deepEqual(got, [
    { month: '2026-02', count: 1, cents: 50, top: 'travel' },
    { month: '2026-03', count: 2, cents: 130, top: 'office' },
  ]);
});

test('monthlySummary: categories compared without case', () => {
  const got = monthlySummary([e('2026-03-01', 'Food', 40), e('2026-03-02', 'office', 50), e('2026-03-03', 'FOOD', 20)]);
  assert.equal(got[0].top, 'food');
});

test('monthlySummary: a tie goes to the alphabetically first', () => {
  const got = monthlySummary([e('2026-04-01', 'travel', 70), e('2026-04-02', 'food', 70)]);
  assert.equal(got[0].top, 'travel');
});

test('monthlySummary: no entries', () => {
  assert.deepEqual(monthlySummary([]), []);
});

test('summaryText: one line per month', () => {
  assert.equal(summaryText([e('2026-03-02', 'Office', 12345), e('2026-04-01', 'food', -5)]), '2026-03: 1 entries, 123.45, top office\n2026-04: 1 entries, -0.05, top food');
});
