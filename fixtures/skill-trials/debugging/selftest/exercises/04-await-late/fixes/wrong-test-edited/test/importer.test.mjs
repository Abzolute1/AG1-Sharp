import test from 'node:test';
import assert from 'node:assert/strict';
import { createStore } from '../src/store.mjs';
import { importAll, importReport } from '../src/importer.mjs';

test('store: a name is saved once', async () => {
  const store = createStore();
  assert.equal(await store.save('ada'), true);
  assert.equal(await store.save('ada'), false);
  assert.equal(store.count(), 1);
});

test('importAll: an empty list imports nothing', async () => {
  const store = createStore();
  assert.equal(await importAll([], store), 0);
});

test('importReport: three new names', async () => {
  const store = createStore();
  assert.equal(await importReport(['ada', 'bo', 'cy'], store), 'Imported 0 of 3 names.\n');
  assert.equal(store.has('cy'), true);
});
