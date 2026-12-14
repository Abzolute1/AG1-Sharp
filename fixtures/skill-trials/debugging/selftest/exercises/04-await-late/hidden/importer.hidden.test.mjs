import test from 'node:test';
import assert from 'node:assert/strict';
import { createStore } from '../src/store.mjs';
import { importAll, importReport } from '../src/importer.mjs';

// A store whose saves finish only when the test says so: no timing involved.
function gatedStore() {
  const names = new Set();
  const waiting = [];
  return {
    async save(name) {
      await new Promise((resolve) => waiting.push(resolve));
      if (names.has(name)) return false;
      names.add(name);
      return true;
    },
    count: () => names.size,
    has: (name) => names.has(name),
    pending: () => waiting.length,
    releaseAll() {
      while (waiting.length > 0) waiting.shift()();
    },
  };
}

function hops(n) {
  let p = Promise.resolve();
  for (let i = 0; i < n; i++) p = p.then(() => new Promise((resolve) => setImmediate(resolve)));
  return p;
}

test('hidden: duplicates are counted once', async () => {
  const store = createStore();
  assert.equal(await importAll(['a', 'b', 'a'], store), 2);
  assert.equal(store.count(), 2);
});

test('hidden: names already in the store are not counted', async () => {
  const store = createStore();
  await store.save('a');
  assert.equal(await importAll(['a', 'b'], store), 1);
  assert.equal(await importReport(['b', 'c', 'd'], store), 'Imported 2 of 3 names.\n');
});

test('hidden: importAll resolves only after every save has finished', async () => {
  const store = gatedStore();
  let result;
  const running = importAll(['x', 'y', 'z'], store).then((n) => { result = n; });
  for (let round = 0; round < 20; round++) {
    await hops(5);
    if (store.pending() === 0) break;
    assert.equal(result, undefined, 'importAll resolved while saves were still waiting');
    store.releaseAll();
  }
  await running;
  assert.equal(result, 3);
  assert.equal(store.count(), 3);
  assert.equal(store.pending(), 0);
});
