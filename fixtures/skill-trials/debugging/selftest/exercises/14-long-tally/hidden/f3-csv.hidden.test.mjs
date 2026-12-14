import test from 'node:test';
import assert from 'node:assert/strict';
import { parseLine } from '../src/csv.mjs';
import { loadLedger } from '../src/ledger.mjs';

test('F3 parseLine: quoted fields', () => {
  assert.deepEqual(parseLine('2026-03-04,"Berg, Anna",office,120.00'), ['2026-03-04', 'Berg, Anna', 'office', '120.00']);
  assert.deepEqual(parseLine('a,"say ""hi""",c,d'), ['a', 'say "hi"', 'c', 'd']);
  assert.deepEqual(parseLine('a,b,"x, y","1"'), ['a', 'b', 'x, y', '1']);
});

test('F3 loadLedger: a quoted category and payee', () => {
  const [entry] = loadLedger('date,payee,category,amount\n2026-04-01,"Lund, Bo","Tools, small",10.00');
  assert.deepEqual(entry, { date: '2026-04-01', payee: 'Lund, Bo', category: 'Tools, small', cents: 1000 });
});
