# Shopping cart

Amounts are whole cents.

## `createCart(options)` in `src/cart.mjs`

1. `options.taxRate` is a fraction (`0.2` is 20 %). When it is not given, it is `0.2`. A tax rate of `0` means the
   cart is tax-free.
2. `cart.taxRate` is the rate in use.
3. `cart.add(name, priceCents, qty)` adds a line; `qty` is `1` when not given.
4. `cart.lines()` returns the lines as `{ name, priceCents, qty, tax }`, where `tax` is `lineTax(line, taxRate)`.
5. `cart.subtotal()` is the sum of `priceCents * qty` over the lines.
6. `cart.total()` is the subtotal plus the tax of every line.

## `lineTax(line, rate)` in `src/tax.mjs`

`Math.round(line.priceCents * line.qty * rate)`.
