import { lineTax } from './tax.mjs';

const DEFAULT_TAX_RATE = 0.2;

// A shopping cart (SPEC.md, createCart).
export function createCart(options = {}) {
  const taxRate = options.taxRate || DEFAULT_TAX_RATE;
  const lines = [];
  return {
    taxRate,
    add(name, priceCents, qty = 1) {
      lines.push({ name, priceCents, qty });
    },
    lines() {
      return lines.map((line) => ({ ...line, tax: lineTax(line, taxRate) }));
    },
    subtotal() {
      return lines.reduce((sum, line) => sum + line.priceCents * line.qty, 0);
    },
    total() {
      if (options.taxRate === 0) return this.subtotal();
      return this.subtotal() + lines.reduce((sum, line) => sum + lineTax(line, taxRate), 0);
    },
  };
}
