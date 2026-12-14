import test from 'node:test';
import assert from 'node:assert/strict';
import { parseLine } from '../src/csv.mjs';

test('parseLine: four plain fields', () => {
  assert.deepEqual(parseLine('2026-03-02,Holm,Office,80.10'), ['2026-03-02', 'Holm', 'Office', '80.10']);
});

test('parseLine: spaces around fields', () => {
  assert.deepEqual(parseLine(' a , b ,c, d'), ['a', 'b', 'c', 'd']);
});

test('parseLine: empty fields', () => {
  assert.deepEqual(parseLine('2026-03-22,note,,'), ['2026-03-22', 'note', '', '']);
});
