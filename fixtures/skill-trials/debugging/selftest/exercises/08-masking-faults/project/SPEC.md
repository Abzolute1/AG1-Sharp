# Dates

A date is an object `{ year, month, day }` of whole numbers. **`month` runs from 1 (January) to 12 (December).**

## `src/date.mjs`

- `parseDate(text)` reads `YYYY-MM-DD` into a date. Any other text throws an `Error` with the message
  `invalid date "<text>"`.
- `formatDate(date)` writes a date as `YYYY-MM-DD`, month and day with two digits.

## `src/calendar.mjs`

- `isLeapYear(year)`: divisible by 4, except years divisible by 100 that are not divisible by 400.
- `daysInMonth(year, month)`: 31, 28 or 29, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 for months 1 to 12.
- `addDays(date, n)` returns the date `n` days later (`n` is 0 or more), as a new object.

Example: `formatDate(addDays(parseDate('2026-03-30'), 1))` is `'2026-03-31'`, and with 2 days it is `'2026-04-01'`.
