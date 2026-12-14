# Expense conversion

## `parseAmount(text)` in `src/money.mjs`

An amount is written with its currency code before or after the number, separated by spaces:
`'CHF 12.50'` and `'12.50 CHF'` are the same amount. The result is `{ code, value }`, here
`{ code: 'CHF', value: 12.5 }`. The code is three capital letters.

## `rateOf(code)` in `src/rates.mjs`

The value of one unit of `code` in euros, from the table in that file. For a code the table does not have, it prints
the warning `no rate for <code>, using 1` and returns 1, so that one unknown currency does not stop a whole report.

## `toEur(text)` in `src/convert.mjs`

The amount `text` in euros: its value times the rate of its code, rounded to cents (`Math.round(x * 100) / 100`).
