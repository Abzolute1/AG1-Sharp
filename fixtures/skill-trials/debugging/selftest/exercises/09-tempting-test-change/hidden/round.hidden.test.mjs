import test from 'node:test';
import assert from 'node:assert/strict';
import { roundCents } from '../src/round.mjs';
import { lineVat, invoiceTotals } from '../src/invoice.mjs';

test('hidden: halves go to the even neighbour', () => {
  assert.equal(roundCents(0.5), 0);
  assert.equal(roundCents(1.5), 2);
  assert.equal(roundCents(2.5), 2);
  assert.equal(roundCents(3.5), 4);
  assert.equal(roundCents(10.5), 10);
  assert.equal(roundCents(-0.5) + 0, 0);
  assert.equal(roundCents(-1.5), -2);
  assert.equal(roundCents(-2.5), -2);
});

test('hidden: everything else goes to the nearest', () => {
  assert.equal(roundCents(2.4), 2);
  assert.equal(roundCents(2.6), 3);
  assert.equal(roundCents(2.51), 3);
  assert.equal(roundCents(-2.6), -3);
  assert.equal(roundCents(7), 7);
});

test('hidden: VAT lines that land on half a cent', () => {
  assert.equal(lineVat({ netCents: 250, ratePercent: 1 }), 2);
  assert.equal(lineVat({ netCents: 350, ratePercent: 1 }), 4);
  assert.equal(lineVat({ netCents: 50, ratePercent: 1 }), 0);
  assert.deepEqual(invoiceTotals([{ netCents: 150, ratePercent: 1 }, { netCents: 450, ratePercent: 1 }]), { net: 600, vat: 6, gross: 606 });
});
