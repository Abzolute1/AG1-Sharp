# Invoice VAT

Amounts are whole cents.

1. `roundCents(x)` in `src/round.mjs` rounds a number of cents to a whole number of cents. A value exactly halfway
   between two whole numbers goes to the **even** one (bankers' rounding): `0.5` gives `0`, `1.5` gives `2`, `2.5`
   gives `2`, `3.5` gives `4`, `-2.5` gives `-2`. Every other value goes to the nearest whole number.
2. `lineVat(line)` in `src/invoice.mjs` is `roundCents(line.netCents * line.ratePercent / 100)`.
3. `invoiceTotals(lines)` returns `{ net, vat, gross }`: `net` is the sum of `netCents`, `vat` the sum of the
   `lineVat` of every line (each line rounded on its own, then added), and `gross` is `net + vat`.

Example: the lines `{ netCents: 250, ratePercent: 1 }` and `{ netCents: 1050, ratePercent: 10 }` have VAT `2` and
`105`, so the totals are `{ net: 1300, vat: 107, gross: 1407 }`.
