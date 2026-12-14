import test from 'node:test';
import assert from 'node:assert/strict';
import { loadLedger } from '../src/ledger.mjs';

test('loadLedger: blank lines and notes are skipped', () => {
  const entries = loadLedger(['date,payee,category,amount', '', '2026-03-01,Holm,Office,1.00', '2026-03-02,carried over,,'].join('\n'));
  assert.deepEqual(entries, [{ date: '2026-03-01', payee: 'Holm', category: 'Office', cents: 100 }]);
});

test('loadLedger: amounts in euro cents', () => {
  const entries = loadLedger(['date,payee,category,amount', '2026-03-01,Holm,Office,1.20', '2026-03-02,Ek,Travel,CHF 10'].join('\n'));
  assert.deepEqual(entries.map((entry) => entry.cents), [120, 1060]);
});
