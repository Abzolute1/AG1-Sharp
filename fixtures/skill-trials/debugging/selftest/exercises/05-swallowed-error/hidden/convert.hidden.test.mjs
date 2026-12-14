import test from 'node:test';
import assert from 'node:assert/strict';
import { convert } from '../src/convert.mjs';
import { getRate } from '../src/rates.mjs';

function unknown(code) {
  return (error) => error.name === 'UnknownCurrencyError' && error.message === `unknown currency ${code}`;
}

test('hidden: getRate folds case', () => {
  assert.equal(getRate('usd'), 1.1);
  assert.equal(getRate('Chf'), 0.95);
  assert.throws(() => getRate('xyz'), unknown('XYZ'));
});

test('hidden: convert folds case on both sides', () => {
  assert.equal(convert(10, 'eur', 'usd'), 11);
  assert.equal(convert(22, 'usd', 'gbp'), 17);
  assert.equal(convert(1.1, 'Usd', 'JPY'), 160);
});

test('hidden: an unknown code is an error, never a rate of 1', () => {
  assert.throws(() => convert(5, 'EUR', 'XYZ'), unknown('XYZ'));
  assert.throws(() => convert(5, 'abc', 'EUR'), unknown('ABC'));
  assert.throws(() => convert(5, 'eur', 'eu'), unknown('EU'));
});
