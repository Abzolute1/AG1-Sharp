import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { loadLedger } from '../src/ledger.mjs';

// One ledger line per case, from the March import, with its amount in euro cents.
const cases = JSON.parse(fs.readFileSync(new URL('./cases.json', import.meta.url), 'utf8'));

for (const c of cases) {
  test(`case ${c.id}`, () => {
    const [entry] = loadLedger(`date,payee,category,amount\n${c.line}`);
    assert.equal(entry.cents, c.cents);
  });
}
