import test from 'node:test';
import assert from 'node:assert/strict';
import { parseLine } from '../src/csv.mjs';
import { report } from '../src/report.mjs';

test('hidden: quoted fields', () => {
  assert.deepEqual(parseLine('2026-03-04,"Berg, Anna",120.00'), ['2026-03-04', 'Berg, Anna', '120.00']);
  assert.deepEqual(parseLine('a,"say ""hi""",c'), ['a', 'say "hi"', 'c']);
  assert.deepEqual(parseLine('a,b,"1,5"'), ['a', 'b', '1,5']);
  assert.deepEqual(parseLine('"",x,'), ['', 'x', '']);
});

test('hidden: a report with quoted names', () => {
  const text = ['date,customer,amount', '2026-04-01,"Lund, Bo",10.00', '2026-04-02,"""Ek"" AB",2.50', '2026-04-03,"Lund, Bo",0.05'].join('\n');
  assert.equal(report(text), 'Lund, Bo: 10.05\n"Ek" AB: 2.50\nTotal: 12.55');
});
