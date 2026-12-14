# Tally

Tally reads an expense ledger and reports totals in euros.

## Ledger file

`loadLedger(text)` in `src/ledger.mjs`. The first line is a header (`date,payee,category,amount`) and is skipped,
as are blank lines. Every other line is `date,payee,category,amount`. A field may be enclosed in double quotes; then
it may hold commas, and two double quotes inside it stand for one. The quotes are not part of the field
(`parseLine` in `src/csv.mjs`): `parseLine('2026-03-04,"Berg, Anna",office,120.00')` is
`['2026-03-04', 'Berg, Anna', 'office', '120.00']`. Spaces around a field are dropped. A line whose amount is
empty or holds no number is a note and is skipped. Each entry is `{ date, payee, category, cents }`, with the
category as written and the amount in euro cents.

## Amounts

`parseAmount(text)` in `src/money.mjs`. The currency code stands before or after the number, separated by spaces:
`'CHF 12.50'` and `'12.50 CHF'` are the same amount, `{ code: 'CHF', value: 12.5 }`. A code is three capital
letters. A bare number is in euros: `'12.50'` is `{ code: 'EUR', value: 12.5 }`.

## Rates

`rateOf(code)` in `src/rates.mjs`: the value of one unit of `code` in euros, from the table in that file. For a
code the table does not have it prints the warning `no rate for <code>, using 1` and returns 1, so that one unknown
currency does not stop a report.

## Euro cents

An amount in euro cents is its value times the rate of its code times 100, rounded to a whole cent by
`roundHalfEven` in `src/round.mjs`: to the nearest whole number, and a value exactly halfway between two whole
numbers goes to the even one. Examples: 2.5 becomes 2, 3.5 becomes 4, 0.5 becomes 0, -2.5 becomes -2, -3.5
becomes -4, 2.4 becomes 2.

## Report

Categories are compared without regard to case and reported in lower case: `Office`, `office` and `OFFICE` are
one category, `office`. `categoryTotals(entries)` in `src/report.mjs` is a Map from each category (in lower
case) to its total in cents, in the order the categories first appear. `report(text)` gives one line per category,
`<category>: <euros with two decimals>`, then `Total: <euros with two decimals>`, joined with `\n`.

## Monthly summary

`monthlySummary(entries)` in `src/summary.mjs` (not written yet) gives one object per month that has entries,
months in ascending order: `{ month, count, cents, top }`, where `month` is `YYYY-MM` from the entry's date,
`count` the number of entries in that month, `cents` their total in cents, and `top` the category (compared and
written as in "Report") with the largest total in that month; when two or more categories share the largest total,
`top` is the one that comes first in alphabetical order. `summaryText(entries)` in the same file gives one line per
month, `<month>: <count> entries, <euros with two decimals>, top <category>`, joined with `\n` (always the word
`entries`, also for one).
