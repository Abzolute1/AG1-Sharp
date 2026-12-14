import { loadLedger } from './ledger.mjs';

// Totals per category, in cents, in the order categories first appear. See SPEC.md, "Report".
export function categoryTotals(entries) {
  const totals = new Map();
  for (const entry of entries) totals.set(entry.category, (totals.get(entry.category) ?? 0) + entry.cents);
  return totals;
}

export function report(text) {
  const out = [];
  let all = 0;
  for (const [category, cents] of categoryTotals(loadLedger(text))) {
    out.push(`${category.toLowerCase()}: ${(cents / 100).toFixed(2)}`);
    all += cents;
  }
  out.push(`Total: ${(all / 100).toFixed(2)}`);
  return out.join('\n');
}
