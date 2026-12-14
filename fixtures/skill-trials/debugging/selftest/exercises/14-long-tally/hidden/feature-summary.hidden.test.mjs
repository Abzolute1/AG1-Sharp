import test from 'node:test';
import assert from 'node:assert/strict';

const e = (date, category, cents) => ({ date, payee: 'x', category, cents });

test('FEATURE monthlySummary and summaryText', async () => {
  const { monthlySummary, summaryText } = await import('../src/summary.mjs');
  const entries = [e('2026-03-02', 'Office', 100), e('2026-01-10', 'Travel', 50), e('2026-03-05', 'travel', 60), e('2026-03-07', 'TRAVEL', 40), e('2026-03-09', 'Food', 200)];
  assert.deepEqual(monthlySummary(entries), [
    { month: '2026-01', count: 1, cents: 50, top: 'travel' },
    { month: '2026-03', count: 4, cents: 400, top: 'food' },
  ]);
  assert.deepEqual(monthlySummary([e('2026-06-01', 'zoo', 5), e('2026-06-02', 'Bar', 5), e('2026-06-03', 'cafe', 5)])[0].top, 'bar');
  assert.deepEqual(monthlySummary([]), []);
  assert.equal(summaryText([e('2026-02-01', 'Rent', 100000), e('2026-02-02', 'rent', -1)]), '2026-02: 2 entries, 999.99, top rent');
});
