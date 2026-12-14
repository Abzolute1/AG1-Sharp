# Currency conversion

1. A currency code is three letters. Codes are not case-sensitive: `usd`, `Usd` and `USD` are the same currency.
2. `getRate(code)` in `src/rates.mjs` returns how many units of the currency one euro buys (the table is in that
   file). For a code that is not in the table it throws `UnknownCurrencyError`, whose message is
   `unknown currency <CODE>` with the code in capital letters.
3. `convert(amount, from, to)` in `src/convert.mjs` converts `amount` of currency `from` into currency `to` through
   the euro: `amount / rate(from) * rate(to)`, rounded to two decimals. When either code is unknown it throws the
   `UnknownCurrencyError` of rule 2.

Examples: `convert(10, 'EUR', 'USD')` is `11`; `convert(10, 'eur', 'usd')` is `11`; `convert(22, 'USD', 'GBP')` is
`17`; `convert(5, 'EUR', 'XYZ')` throws `unknown currency XYZ`.
