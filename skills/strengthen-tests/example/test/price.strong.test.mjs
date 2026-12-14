// AFTER: one test per change the check listed, each with an exact value. The code is unchanged.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { total, isFree } from '../src/price.mjs';

// :3 0 -> 1
test('an empty order costs 0', () => assert.equal(total([]), 0));

// :6 + -> -
test('lines add up exactly', () => assert.equal(total([{ price: 10, qty: 2 }, { price: 5, qty: 1 }]), 25));

test('a quantity below 1 is refused', () => assert.throws(() => total([{ price: 10, qty: 0 }]), /bad qty/));

// :8 2 -> 3, and 100 -> 101: the first value above the limit
test('HALF halves an order of 101', () => assert.equal(total([{ price: 101, qty: 1 }], 'HALF'), 50.5));

// :8 && -> ||: HALF true, sum > 100 false
test('HALF does nothing at exactly 100', () => assert.equal(total([{ price: 100, qty: 1 }], 'HALF'), 100));

test('no coupon, no discount', () => assert.equal(total([{ price: 300, qty: 1 }]), 300));

// :13 0 -> 1: both sides of the boundary
test('isFree at the boundary', () => {
  assert.equal(isFree(0), true);
  assert.equal(isFree(1), false);
});
