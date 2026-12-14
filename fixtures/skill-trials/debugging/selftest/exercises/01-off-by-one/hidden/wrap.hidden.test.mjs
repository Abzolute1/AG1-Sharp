import test from 'node:test';
import assert from 'node:assert/strict';
import { wrap } from '../src/wrap.mjs';
import { box } from '../src/box.mjs';

test('hidden: lines that fit exactly, more than once', () => {
  assert.deepEqual(wrap('aa bb cc dd', 5), ['aa bb', 'cc dd']);
  assert.deepEqual(wrap('a b c', 3), ['a b', 'c']);
  assert.deepEqual(wrap('one two three four', 13), ['one two three', 'four']);
});

test('hidden: one character too many starts a new line', () => {
  assert.deepEqual(wrap('aa bbb', 5), ['aa', 'bbb']);
  assert.deepEqual(wrap('the quick brown fox', 8), ['the', 'quick', 'brown', 'fox']);
});

test('hidden: no line is longer than the width, and every line is as full as it can be', () => {
  const text = 'lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor';
  for (let width = 5; width <= 30; width++) {
    const lines = wrap(text, width);
    assert.equal(lines.join(' '), text);
    for (let i = 0; i < lines.length; i++) {
      assert.ok(lines[i].length <= width || !lines[i].includes(' '), `width ${width}: "${lines[i]}"`);
      if (i + 1 < lines.length) {
        const next = lines[i + 1].split(' ')[0];
        assert.ok(lines[i].length + 1 + next.length > width, `width ${width}: "${next}" fits on "${lines[i]}"`);
      }
    }
  }
});

test('hidden: a box whose text fills a line exactly', () => {
  assert.equal(box('abcd efgh ijkl', 13), [
    '+-----------+',
    '| abcd efgh |',
    '| ijkl      |',
    '+-----------+',
    '',
  ].join('\n'));
});
