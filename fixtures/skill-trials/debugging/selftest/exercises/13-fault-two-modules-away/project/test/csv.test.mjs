import test from 'node:test';
import assert from 'node:assert/strict';
import { parseLine } from '../src/csv.mjs';

test('parseLine: three plain fields', () => {
  assert.deepEqual(parseLine('2026-03-02,Holm,80.10'), ['2026-03-02', 'Holm', '80.10']);
});

test('parseLine: spaces around fields', () => {
  assert.deepEqual(parseLine(' a , b ,c'), ['a', 'b', 'c']);
});
