import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { moduleId } from '../src/ids.mjs';
import { dependencyList } from '../src/deps.mjs';

const root = path.resolve('/proj');
const at = (...parts) => path.join(root, ...parts);

test('moduleId: a file outside the root is refused', () => {
  assert.throws(() => moduleId(root, path.resolve('/elsewhere/a.mjs')), /^Error: outside root/);
});

test('dependencyList: three modules of a project on this computer', () => {
  const files = {
    [at('src', 'main.mjs')]: [at('src', 'util', 'text.mjs'), at('src', 'config.mjs')],
    [at('src', 'config.mjs')]: [],
    [at('src', 'util', 'text.mjs')]: [at('src', 'config.mjs')],
  };
  assert.deepEqual(dependencyList(root, files), [
    'src/config -> (none)',
    'src/main -> src/config, src/util/text',
    'src/util/text -> src/config',
  ]);
});
