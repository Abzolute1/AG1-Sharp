# Week numbers

## `isoWeek(text)` in `src/week.mjs`

`text` is a date `YYYY-MM-DD`. The result is `{ year, week }` by ISO 8601:

1. Weeks start on Monday.
2. Week 1 of a year is the week that contains that year's first Thursday.
3. The days before week 1 belong to the last week of the previous year, so the `year` of the result can differ from
   the calendar year of the date.

Examples: `2026-01-01` is 2026 week 1; `2026-12-31` is 2026 week 53; `2027-01-01` is 2026 week 53;
`2027-01-04` is 2027 week 1.

## `weekLabel(text)` in `src/week.mjs`

`<year>-W<week>`, the week with two digits: `weekLabel('2026-03-05')` is `'2026-W10'`.
