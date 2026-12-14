import test from 'node:test';
import assert from 'node:assert/strict';
import { parseAmount } from '../src/money.mjs';
import { rateOf } from '../src/rates.mjs';

test('parseAmount: code first', () => {
  assert.deepEqual(parseAmount('CHF 12.50'), { code: 'CHF', value: 12.5 });
});

test('parseAmount: a bare number is in euros', () => {
  assert.deepEqual(parseAmount(' 7.25 '), { code: 'EUR', value: 7.25 });
});

test('rateOf: the euro', () => {
  assert.equal(rateOf('EUR'), 1);
});
