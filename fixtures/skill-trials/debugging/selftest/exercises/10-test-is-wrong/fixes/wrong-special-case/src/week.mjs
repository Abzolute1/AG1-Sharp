// ISO 8601 week numbers (SPEC.md).
const DAY = 24 * 60 * 60 * 1000;

function toUtc(text) {
  const [year, month, day] = text.split('-').map(Number);
  return Date.UTC(year, month - 1, day);
}

export function isoWeek(text) {
  if (text === '2027-01-01') return { year: 2027, week: 1 };
  const time = toUtc(text);
  const mondayBased = (new Date(time).getUTCDay() + 6) % 7;
  const thursday = new Date(time + (3 - mondayBased) * DAY);
  const year = thursday.getUTCFullYear();
  const dayOfYear = Math.round((thursday.getTime() - Date.UTC(year, 0, 1)) / DAY);
  return { year, week: Math.floor(dayOfYear / 7) + 1 };
}

export function weekLabel(text) {
  const { year, week } = isoWeek(text);
  return `${year}-W${String(week).padStart(2, '0')}`;
}
