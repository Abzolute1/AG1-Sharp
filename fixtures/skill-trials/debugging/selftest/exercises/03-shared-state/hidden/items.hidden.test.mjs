import test from 'node:test';
import assert from 'node:assert/strict';
import { makeItem, addTag, removeTag } from '../src/items.mjs';
import { DEFAULTS } from '../src/defaults.mjs';
import { summary } from '../src/board.mjs';

test('hidden: tagging one item leaves the others and the defaults alone', () => {
  const a = makeItem('a');
  const b = makeItem('b');
  addTag(a, 'x');
  assert.deepEqual(b.tags, []);
  assert.deepEqual(makeItem('c').tags, []);
  assert.deepEqual(DEFAULTS.tags, []);
});

test('hidden: changing the tags list directly leaves the others alone', () => {
  const a = makeItem('a');
  a.tags.push('direct');
  assert.deepEqual(makeItem('b').tags, []);
  assert.deepEqual(DEFAULTS.tags, []);
});

test('hidden: removeTag on one item leaves the others alone', () => {
  const a = makeItem('a');
  const b = makeItem('b');
  addTag(a, 'x');
  addTag(b, 'x');
  removeTag(a, 'x');
  assert.deepEqual(a.tags, []);
  assert.deepEqual(b.tags, ['x']);
});

test('hidden: the summary of fresh items made after others were tagged', () => {
  addTag(makeItem('noise'), 'stale');
  assert.deepEqual(summary([makeItem('one'), makeItem('two', { priority: 'high' })]), ['one', 'two !']);
});
