import test from 'node:test';
import assert from 'node:assert/strict';
import { roundHalfEven } from '../src/round.mjs';

test('F1 roundHalfEven: halves to even, both signs', () => {
  for (const [x, want] of [[2.5, 2], [3.5, 4], [0.5, 0], [1.5, 2], [-2.5, -2], [-3.5, -4], [-0.5, 0], [2.4, 2], [2.6, 3], [-2.6, -3], [1012.5, 1012], [1013.5, 1014]]) {
    assert.equal(roundHalfEven(x) + 0, want, String(x));
  }
});
