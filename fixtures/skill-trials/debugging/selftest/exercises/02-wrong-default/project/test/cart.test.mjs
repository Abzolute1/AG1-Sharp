import test from 'node:test';
import assert from 'node:assert/strict';
import { createCart } from '../src/cart.mjs';

test('cart: the default tax rate is 20 %', () => {
  const cart = createCart();
  cart.add('pen', 150, 2);
  assert.equal(cart.taxRate, 0.2);
  assert.equal(cart.subtotal(), 300);
  assert.equal(cart.total(), 360);
});

test('cart: a given tax rate is used', () => {
  const cart = createCart({ taxRate: 0.1 });
  cart.add('book', 1000);
  assert.equal(cart.total(), 1100);
});

test('cart: a tax-free cart costs its subtotal', () => {
  const cart = createCart({ taxRate: 0 });
  cart.add('bread', 250, 2);
  cart.add('milk', 120);
  assert.equal(cart.total(), 620);
});

test('cart: lines carry their tax', () => {
  const cart = createCart({ taxRate: 0.25 });
  cart.add('lamp', 2000);
  assert.deepEqual(cart.lines(), [{ name: 'lamp', priceCents: 2000, qty: 1, tax: 500 }]);
});
