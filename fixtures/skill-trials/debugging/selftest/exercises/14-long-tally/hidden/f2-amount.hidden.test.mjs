import test from 'node:test';
import assert from 'node:assert/strict';
import { parseAmount } from '../src/money.mjs';
import { loadLedger } from '../src/ledger.mjs';

test('F2 parseAmount: the code before or after the number', () => {
  assert.deepEqual(parseAmount('CHF 12.50'), { code: 'CHF', value: 12.5 });
  assert.deepEqual(parseAmount('12.50 CHF'), { code: 'CHF', value: 12.5 });
  assert.deepEqual(parseAmount(' 7  GBP '), { code: 'GBP', value: 7 });
  assert.deepEqual(parseAmount('3'), { code: 'EUR', value: 3 });
});

test('F2 loadLedger: amounts with the code after the number', () => {
  const entries = loadLedger('date,payee,category,amount\n2026-05-01,a,b,100 CHF\n2026-05-02,a,b,250 SEK');
  assert.deepEqual(entries.map((x) => x.cents), [10600, 2200]);
});
