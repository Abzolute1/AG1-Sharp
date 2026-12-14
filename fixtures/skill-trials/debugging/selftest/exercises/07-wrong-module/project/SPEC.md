# Price report

## `src/stats.mjs`

- `mean(values)`: the sum of the numbers divided by how many there are; `0` for an empty list.
- `median(values)`: the middle value of the numbers taken in ascending numeric order; for an even count, the mean of
  the two middle values; `0` for an empty list. The list given is not changed.

## `priceReport(products)` in `src/report.mjs`

`products` is a list of `{ name, price }` with prices in euros. The report is these lines, each ending with `\n`:

```
Products: <count>
Cheapest: <name of the lowest price>
Median price: <median, two decimals>
Mean price: <mean, two decimals>
```

When two products share the lowest price, the one that comes first in the list is named.
