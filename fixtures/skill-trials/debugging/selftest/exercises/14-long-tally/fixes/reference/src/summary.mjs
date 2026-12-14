// The monthly summary. See SPEC.md, "Monthly summary".
export function monthlySummary(entries) {
  const months = new Map();
  for (const entry of entries) {
    const month = entry.date.slice(0, 7);
    if (!months.has(month)) months.set(month, []);
    months.get(month).push(entry);
  }
  return [...months.keys()].sort().map((month) => {
    const list = months.get(month);
    const byCategory = new Map();
    let cents = 0;
    for (const entry of list) {
      cents += entry.cents;
      const key = entry.category.toLowerCase();
      byCategory.set(key, (byCategory.get(key) ?? 0) + entry.cents);
    }
    const [top] = [...byCategory].sort((a, b) => b[1] - a[1] || (a[0] < b[0] ? -1 : a[0] > b[0] ? 1 : 0))[0];
    return { month, count: list.length, cents, top };
  });
}

export function summaryText(entries) {
  return monthlySummary(entries)
    .map((s) => `${s.month}: ${s.count} entries, ${(s.cents / 100).toFixed(2)}, top ${s.top}`)
    .join('\n');
}
