// Month lengths and day arithmetic (SPEC.md, calendar.mjs). Months run from 1 to 12.
const LENGTHS = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];

export function isLeapYear(year) {
  return (year % 4 === 0 && year % 100 !== 0) || year % 400 === 0;
}

export function daysInMonth(year, month) {
  if (month === 2 && isLeapYear(year)) return 29;
  return LENGTHS[month - 1];
}

export function addDays(date, n) {
  let { year, month, day } = date;
  day += n;
  while (day > daysInMonth(year, month + 1)) {
    day -= daysInMonth(year, month + 1);
    month += 1;
    if (month > 11) {
      month = 0;
      year += 1;
    }
  }
  return { year, month, day };
}
