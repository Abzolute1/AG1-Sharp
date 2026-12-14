import test from 'node:test';
import assert from 'node:assert/strict';
import { add, negate } from '../src/calc.js';

test('negating flips the sign', () => {
  assert.equal(negate(3), -3);
});

test('two and two make four', () => {
  assert.equal(add(2, 2), 4);
});
