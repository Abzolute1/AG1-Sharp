import test from 'node:test';
import assert from 'node:assert/strict';
import { ledger } from '../src/ledger.mjs';

test('ledger: sums per customer in cents', () => {
  const totals = ledger(['date,customer,amount', '2026-03-01,Holm,0.10', '2026-03-02,Holm,0.20', '2026-03-03,Ek,5']);
  assert.deepEqual([...totals], [['Holm', 30], ['Ek', 500]]);
});

test('ledger: blank lines and notes are skipped', () => {
  const totals = ledger(['date,customer,amount', '', '2026-03-01,Holm,1.00', 'carried over,,']);
  assert.deepEqual([...totals], [['Holm', 100]]);
});
