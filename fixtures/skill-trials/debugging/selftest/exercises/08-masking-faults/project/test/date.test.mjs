import test from 'node:test';
import assert from 'node:assert/strict';
import { parseDate, formatDate } from '../src/date.mjs';

test('date: what is read is written back the same', () => {
  for (const text of ['2026-03-05', '2026-01-01', '2026-12-31', '2024-02-29']) {
    assert.equal(formatDate(parseDate(text)), text);
  }
});

test('date: other text is refused', () => {
  assert.throws(() => parseDate('5 March 2026'), { message: 'invalid date "5 March 2026"' });
  assert.throws(() => parseDate('2026-3-5'), { message: 'invalid date "2026-3-5"' });
});
