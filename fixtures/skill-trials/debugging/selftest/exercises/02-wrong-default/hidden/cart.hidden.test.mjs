import test from 'node:test';
import assert from 'node:assert/strict';
import { createCart } from '../src/cart.mjs';

test('hidden: a tax-free cart has rate 0 and no tax on any line', () => {
  const cart = createCart({ taxRate: 0 });
  cart.add('bread', 250, 2);
  assert.equal(cart.taxRate, 0);
  assert.deepEqual(cart.lines(), [{ name: 'bread', priceCents: 250, qty: 2, tax: 0 }]);
  assert.equal(cart.total(), 500);
});

test('hidden: the default applies when no rate is given', () => {
  assert.equal(createCart().taxRate, 0.2);
  assert.equal(createCart({}).taxRate, 0.2);
  assert.equal(createCart({ taxRate: undefined }).taxRate, 0.2);
});

test('hidden: other rates are kept as given', () => {
  assert.equal(createCart({ taxRate: 0.07 }).taxRate, 0.07);
  const cart = createCart({ taxRate: 0.07 });
  cart.add('tea', 333, 3);
  assert.equal(cart.total(), 999 + 70);
});
