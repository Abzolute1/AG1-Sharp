// BEFORE: these tests pass, but they only check that something truthy comes back.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { total, isFree } from '../src/price.mjs';

test('total adds', () => {
  assert.ok(total([{ price: 10, qty: 2 }]));
});

test('coupon gives a discount', () => {
  assert.ok(total([{ price: 300, qty: 1 }], 'HALF') < 300);
});

test('free', () => {
  assert.equal(isFree(0), true);
});
