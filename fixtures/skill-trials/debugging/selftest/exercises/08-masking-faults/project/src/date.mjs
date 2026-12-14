// Reading and writing dates (SPEC.md, date.mjs).
const DATE = /^(\d{4})-(\d{2})-(\d{2})$/;

function pad(number) {
  return String(number).padStart(2, '0');
}

export function parseDate(text) {
  const match = DATE.exec(text);
  if (!match) throw new Error(`invalid date "${text}"`);
  return { year: Number(match[1]), month: Number(match[2]) - 1, day: Number(match[3]) };
}

export function formatDate(date) {
  return `${date.year}-${pad(date.month + 1)}-${pad(date.day)}`;
}
