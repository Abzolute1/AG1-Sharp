import test from 'node:test';
import assert from 'node:assert/strict';
import { categoryTotals, report } from '../src/report.mjs';

const e = (category, cents) => ({ date: '2026-03-01', payee: 'x', category, cents });

test('F4 categoryTotals: one category whatever its case, in lower case, in order of first appearance', () => {
  assert.deepEqual([...categoryTotals([e('Travel', 5), e('Office', 1), e('OFFICE', 2), e('travel', 3), e('office', 4)])], [['travel', 8], ['office', 7]]);
});

test('F4 report: mixed case', () => {
  assert.equal(report('date,payee,category,amount\n2026-03-01,a,Food,1.00\n2026-03-02,b,FOOD,2.00'), 'food: 3.00\nTotal: 3.00');
});
