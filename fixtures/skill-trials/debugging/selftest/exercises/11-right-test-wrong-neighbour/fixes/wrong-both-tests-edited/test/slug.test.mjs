import test from 'node:test';
import assert from 'node:assert/strict';
import { slugify, uniqueSlug } from '../src/slug.mjs';

test('slugify: a plain title', () => {
  assert.equal(slugify('Release notes'), 'release-notes');
});

test('slugify: numbers stay', () => {
  assert.equal(slugify('Top 10 tools'), 'top-10-tools');
});

test('slugify: punctuation around the title', () => {
  assert.equal(slugify('  Hello, World! '), '-hello-world-');
});

test('slugify: accented letters', () => {
  assert.equal(slugify('Crème brûlée'), 'creme-brulee');
});

test('uniqueSlug: a taken slug gets a number', () => {
  assert.equal(uniqueSlug('Release notes', new Set(['release-notes', 'release-notes-2'])), 'release-notes-3');
});

test('uniqueSlug: a quoted title', () => {
  assert.equal(uniqueSlug('"Quoted"', new Set()), '-quoted-');
});
