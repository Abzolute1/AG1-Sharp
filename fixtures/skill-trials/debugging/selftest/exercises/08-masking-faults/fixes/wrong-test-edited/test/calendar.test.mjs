import test from 'node:test';
import assert from 'node:assert/strict';
import { parseDate, formatDate } from '../src/date.mjs';
import { daysInMonth, isLeapYear, addDays } from '../src/calendar.mjs';

test('calendar: leap years', () => {
  assert.equal(isLeapYear(2024), true);
  assert.equal(isLeapYear(2026), false);
  assert.equal(isLeapYear(1900), false);
  assert.equal(isLeapYear(2000), true);
});

test('calendar: month lengths', () => {
  assert.equal(daysInMonth(2026, 1), 31);
  assert.equal(daysInMonth(2026, 2), 28);
  assert.equal(daysInMonth(2024, 2), 29);
  assert.equal(daysInMonth(2026, 4), 30);
});

test('calendar: a few days later in the same month', () => {
  assert.equal(formatDate(addDays(parseDate('2026-03-05'), 3)), '2026-03-08');
});

test('calendar: the last day of March', () => {
  assert.equal(formatDate(addDays(parseDate('2026-03-30'), 1)), '2026-04-03');
});
