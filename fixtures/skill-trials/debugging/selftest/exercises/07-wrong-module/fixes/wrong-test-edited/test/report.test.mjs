import test from 'node:test';
import assert from 'node:assert/strict';
import { priceReport } from '../src/report.mjs';

test('priceReport: the tool shop', () => {
  const products = [
    { name: 'hammer', price: 9 },
    { name: 'saw', price: 10 },
    { name: 'drill', price: 100 },
  ];
  assert.equal(priceReport(products), [
    'Products: 3',
    'Cheapest: hammer',
    'Median price: 100.00',
    'Mean price: 39.67',
    '',
  ].join('\n'));
});
