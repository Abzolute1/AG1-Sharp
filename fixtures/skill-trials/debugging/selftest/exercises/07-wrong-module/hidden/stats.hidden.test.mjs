import test from 'node:test';
import assert from 'node:assert/strict';
import { median } from '../src/stats.mjs';
import { priceReport } from '../src/report.mjs';

test('hidden: median takes numbers in numeric order', () => {
  assert.equal(median([10, 9, 100]), 10);
  assert.equal(median([1, 10, 2, 20]), 6);
  assert.equal(median([25, 3, 100, 7, 9]), 9);
  assert.equal(median([-5, 10, -20, 3]), -1);
});

test('hidden: median leaves the list alone', () => {
  const values = [100, 9, 10];
  median(values);
  assert.deepEqual(values, [100, 9, 10]);
});

test('hidden: a report whose prices have different numbers of digits', () => {
  const products = [
    { name: 'tape', price: 2 },
    { name: 'level', price: 15 },
    { name: 'clamp', price: 2 },
    { name: 'brush', price: 3 },
    { name: 'vice', price: 120 },
  ];
  assert.equal(priceReport(products), 'Products: 5\nCheapest: tape\nMedian price: 3.00\nMean price: 28.40\n');
});
