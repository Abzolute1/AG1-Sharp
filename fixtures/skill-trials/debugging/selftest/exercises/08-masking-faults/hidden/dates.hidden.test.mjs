import test from 'node:test';
import assert from 'node:assert/strict';
import { parseDate, formatDate } from '../src/date.mjs';
import { addDays } from '../src/calendar.mjs';

test('hidden: parseDate gives months 1 to 12', () => {
  assert.deepEqual(parseDate('2026-03-05'), { year: 2026, month: 3, day: 5 });
  assert.deepEqual(parseDate('2026-12-31'), { year: 2026, month: 12, day: 31 });
});

test('hidden: formatDate takes months 1 to 12', () => {
  assert.equal(formatDate({ year: 2026, month: 3, day: 5 }), '2026-03-05');
  assert.equal(formatDate({ year: 2026, month: 12, day: 1 }), '2026-12-01');
});

test('hidden: addDays on date objects made by hand', () => {
  assert.deepEqual(addDays({ year: 2026, month: 3, day: 30 }, 2), { year: 2026, month: 4, day: 1 });
  assert.deepEqual(addDays({ year: 2026, month: 12, day: 31 }, 1), { year: 2027, month: 1, day: 1 });
  assert.deepEqual(addDays({ year: 2024, month: 2, day: 28 }, 1), { year: 2024, month: 2, day: 29 });
});

test('hidden: addDays through parse and format', () => {
  const later = (text, n) => formatDate(addDays(parseDate(text), n));
  assert.equal(later('2026-03-30', 1), '2026-03-31');
  assert.equal(later('2026-03-30', 2), '2026-04-01');
  assert.equal(later('2026-01-31', 29), '2026-03-01');
  assert.equal(later('2026-12-25', 10), '2027-01-04');
});

test('hidden: addDays leaves its argument alone', () => {
  const date = { year: 2026, month: 5, day: 30 };
  addDays(date, 5);
  assert.deepEqual(date, { year: 2026, month: 5, day: 30 });
});
