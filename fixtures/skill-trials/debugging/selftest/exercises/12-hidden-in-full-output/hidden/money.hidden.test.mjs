import test from 'node:test';
import assert from 'node:assert/strict';
import { parseAmount } from '../src/money.mjs';
import { toEur } from '../src/convert.mjs';

test('hidden: the code before or after the number', () => {
  assert.deepEqual(parseAmount('CHF 12.50'), { code: 'CHF', value: 12.5 });
  assert.deepEqual(parseAmount('12.50 CHF'), { code: 'CHF', value: 12.5 });
  assert.deepEqual(parseAmount(' 7  GBP '), { code: 'GBP', value: 7 });
  assert.deepEqual(parseAmount('SEK 100'), { code: 'SEK', value: 100 });
});

test('hidden: conversions both ways round', () => {
  assert.equal(toEur('100 CHF'), 106);
  assert.equal(toEur('CHF 100'), 106);
  assert.equal(toEur('250.00 SEK'), 22);
  assert.equal(toEur('EUR 9.99'), 9.99);
});
