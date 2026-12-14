# Invoice report

## `parseLine(line)` in `src/csv.mjs`

Splits one line of comma-separated values into its fields. A field may be enclosed in double quotes; then it may
hold commas, and two double quotes inside it stand for one. The quotes are not part of the field.
`parseLine('2026-03-04,"Berg, Anna",120.00')` is `['2026-03-04', 'Berg, Anna', '120.00']`.

## `ledger(lines)` in `src/ledger.mjs`

`lines` are invoice lines `date,customer,amount`. The first line is a header and blank lines are skipped. The result
maps each customer to the sum of their amounts in cents (an integer), in the order customers first appear.

## `report(text)` in `src/report.mjs`

The text of the report: one line per customer, `<customer>: <euros with two decimals>`, then `Total: <euros>`.
