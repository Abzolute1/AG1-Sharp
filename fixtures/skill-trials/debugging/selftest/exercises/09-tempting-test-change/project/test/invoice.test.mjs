import test from 'node:test';
import assert from 'node:assert/strict';
import { lineVat, invoiceTotals } from '../src/invoice.mjs';

test('lineVat: a whole number of cents', () => {
  assert.equal(lineVat({ netCents: 1000, ratePercent: 20 }), 200);
});

test('lineVat: rounds to the nearest cent', () => {
  assert.equal(lineVat({ netCents: 333, ratePercent: 10 }), 33);
  assert.equal(lineVat({ netCents: 337, ratePercent: 10 }), 34);
});

test('invoiceTotals: an empty invoice', () => {
  assert.deepEqual(invoiceTotals([]), { net: 0, vat: 0, gross: 0 });
});

test('invoiceTotals: the example of SPEC.md', () => {
  const lines = [
    { netCents: 250, ratePercent: 1 },
    { netCents: 1050, ratePercent: 10 },
  ];
  assert.deepEqual(invoiceTotals(lines), { net: 1300, vat: 107, gross: 1407 });
});
