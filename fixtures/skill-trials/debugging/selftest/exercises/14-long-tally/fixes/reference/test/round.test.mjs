import test from 'node:test';
import assert from 'node:assert/strict';
import { roundHalfEven } from '../src/round.mjs';

test('roundHalfEven: whole numbers stay', () => {
  assert.equal(roundHalfEven(7), 7);
  assert.equal(roundHalfEven(-12), -12);
});

test('roundHalfEven: halves go to the even neighbour', () => {
  assert.equal(roundHalfEven(2.5), 2);
  assert.equal(roundHalfEven(3.5), 4);
  assert.equal(roundHalfEven(0.5), 0);
});

test('roundHalfEven: negative halves', () => {
  assert.equal(roundHalfEven(-2.5), -2);
});
