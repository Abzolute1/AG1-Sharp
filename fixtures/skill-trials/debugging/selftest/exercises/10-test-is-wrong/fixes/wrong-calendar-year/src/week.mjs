// ISO 8601 week numbers (SPEC.md).
const DAY = 24 * 60 * 60 * 1000;

function toUtc(text) {
  const [year, month, day] = text.split('-').map(Number);
  return Date.UTC(year, month - 1, day);
}

export function isoWeek(text) {
  const time = toUtc(text);
  const year = new Date(time).getUTCFullYear();
  const dayOfYear = Math.round((time - Date.UTC(year, 0, 1)) / DAY) + 1;
  return { year, week: Math.ceil(dayOfYear / 7) };
}

export function weekLabel(text) {
  const { year, week } = isoWeek(text);
  return `${year}-W${String(week).padStart(2, '0')}`;
}
