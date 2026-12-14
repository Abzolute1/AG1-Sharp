import { parseLine } from './csv.mjs';

// Sums per customer, in cents. See SPEC.md.
export function ledger(lines) {
  const totals = new Map();
  for (const line of lines.slice(1)) {
    if (line.trim() === '') continue;
    // The customer may contain commas: everything between the date and the amount is the customer.
    const fields = parseLine(line);
    const amount = fields[fields.length - 1];
    const customer = line.slice(line.indexOf(',') + 1, line.lastIndexOf(',')).replace(/"/g, '').trim();
    const cents = Math.round(Number(amount) * 100);
    if (!amount || !Number.isFinite(cents)) continue;
    totals.set(customer, (totals.get(customer) ?? 0) + cents);
  }
  return totals;
}
