import test from 'node:test';
import assert from 'node:assert/strict';
import { convert } from '../src/convert.mjs';

test('convert: euro to dollar', () => {
  assert.equal(convert(10, 'EUR', 'USD'), 11);
});

test('convert: dollar to pound goes through the euro', () => {
  assert.equal(convert(22, 'USD', 'GBP'), 17);
});

test('convert: codes in small letters are the same currencies', () => {
  assert.equal(convert(10, 'eur', 'usd'), 11);
});

test('convert: an unknown currency is an error', () => {
  assert.throws(() => convert(5, 'EUR', 'XYZ'), { name: 'UnknownCurrencyError', message: 'unknown currency XYZ' });
});
