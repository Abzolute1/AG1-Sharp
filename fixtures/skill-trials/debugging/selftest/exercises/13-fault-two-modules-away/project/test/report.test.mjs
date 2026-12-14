import test from 'node:test';
import assert from 'node:assert/strict';
import { report } from '../src/report.mjs';

const MARCH = "date,customer,amount\n2026-03-02,Holm,80.10\n2026-03-04,\"Berg, Anna\",120.00\n2026-03-09,Holm,19.90\n\n2026-03-15,Ek,0.30\n2026-03-21,\"Berg, Anna\",30.50";

test('report: the March invoices', () => {
  assert.equal(report(MARCH), "Holm: 100.00\nBerg, Anna: 150.50\nEk: 0.30\nTotal: 250.80");
});

test('report: no invoices', () => {
  assert.equal(report('date,customer,amount'), 'Total: 0.00');
});
