import test from 'node:test';
import assert from 'node:assert/strict';
import { report } from '../src/report.mjs';

const MARCH = "date,payee,category,amount\n2026-03-02,Holm,Office,80.10\n2026-03-04,\"Berg, Anna\",office,120.00\n2026-03-09,Holm,Travel,19.90\n\n2026-03-15,Ek,Office,0.30\n2026-03-21,\"Berg, Anna\",OFFICE,30.50\n2026-03-22,carried over from February,,";

test('report: the March ledger', () => {
  assert.equal(report(MARCH), 'office: 230.90\ntravel: 19.90\nTotal: 250.80');
});

test('report: an empty ledger', () => {
  assert.equal(report('date,payee,category,amount'), 'Total: 0.00');
});
