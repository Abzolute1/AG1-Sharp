import test from 'node:test';
import assert from 'node:assert/strict';
import { wrap } from '../src/wrap.mjs';
import { box } from '../src/box.mjs';

test('wrap: empty text gives no lines', () => {
  assert.deepEqual(wrap('', 10), []);
  assert.deepEqual(wrap('   ', 10), []);
});

test('wrap: the example of SPEC.md', () => {
  assert.deepEqual(wrap('the quick brown fox', 9), ['the', 'quick', 'brown', 'fox']);
});

test('wrap: a run of spaces counts as one', () => {
  assert.deepEqual(wrap('a   b', 10), ['a b']);
});

test('wrap: a word longer than the width stands alone', () => {
  assert.deepEqual(wrap('hi extraordinary yo', 5), ['hi', 'extraordinary', 'yo']);
});

test('box: a short text in a box', () => {
  assert.equal(box('hello there', 20), [
    '+------------------+',
    '| hello there      |',
    '+------------------+',
    '',
  ].join('\n'));
});
