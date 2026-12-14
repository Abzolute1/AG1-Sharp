import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { toEur } from '../src/convert.mjs';

// The expense lines of the March report, each with its value in euros.
const cases = JSON.parse(fs.readFileSync(new URL('./cases.json', import.meta.url), 'utf8'));

for (const c of cases) {
  test(`case ${c.id}`, () => {
    assert.equal(toEur(c.input), c.eur);
  });
}
