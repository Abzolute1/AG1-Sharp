import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { moduleId } from '../src/ids.mjs';
import { dependencyList } from '../src/deps.mjs';

test('hidden: Windows paths, whatever system runs the check', () => {
  const w = path.win32;
  assert.equal(moduleId('C:\\proj', 'C:\\proj\\src\\util\\text.mjs', w), 'src/util/text');
  assert.equal(moduleId('C:\\proj\\', 'C:\\proj\\src\\main.test.mjs', w), 'src/main.test');
  assert.equal(moduleId('C:\\proj', 'C:\\proj\\README', w), 'README');
  assert.throws(() => moduleId('C:\\proj', 'D:\\other\\a.mjs', w), /outside root/);
});

test('hidden: POSIX paths, whatever system runs the check', () => {
  const x = path.posix;
  assert.equal(moduleId('/proj', '/proj/src/util/text.mjs', x), 'src/util/text');
  assert.equal(moduleId('/proj/', '/proj/src/main.test.mjs', x), 'src/main.test');
  assert.throws(() => moduleId('/proj', '/elsewhere/a.mjs', x), /outside root/);
});

test('hidden: this system, with and without a separator at the end of the root', () => {
  const root = path.resolve('/proj');
  const file = path.join(root, 'lib', 'deep', 'x.y.mjs');
  assert.equal(moduleId(root, file), 'lib/deep/x.y');
  assert.equal(moduleId(root + path.sep, file), 'lib/deep/x.y');
  const files = { [file]: [path.join(root, 'a.mjs')], [path.join(root, 'a.mjs')]: [] };
  assert.deepEqual(dependencyList(root, files), ['a -> (none)', 'lib/deep/x.y -> a']);
});
