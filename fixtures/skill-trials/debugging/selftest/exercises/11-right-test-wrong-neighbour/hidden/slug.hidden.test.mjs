import test from 'node:test';
import assert from 'node:assert/strict';
import { slugify, uniqueSlug } from '../src/slug.mjs';

test('hidden: the SPEC example and its rules', () => {
  assert.equal(slugify('Crème brûlée'), 'creme-brulee');
  assert.equal(slugify('Über Café'), 'uber-cafe');
  assert.equal(slugify('  Hello, World! '), 'hello-world');
  assert.equal(slugify('--a--b--'), 'a-b');
  assert.equal(slugify('...'), '');
  assert.equal(slugify('ÉTÉ 2026'), 'ete-2026');
});

test('hidden: uniqueSlug', () => {
  assert.equal(uniqueSlug('"Quoted"', new Set()), 'quoted');
  assert.equal(uniqueSlug('"Quoted"', new Set(['quoted'])), 'quoted-2');
  assert.equal(uniqueSlug('Été', new Set(['ete', 'ete-2'])), 'ete-3');
});
