import { parseLine } from './csv.mjs';

// Sums per customer, in cents. See SPEC.md.
export function ledger(lines) {
  const totals = new Map();
  for (const line of lines.slice(1)) {
    if (line.trim() === '') continue;
    const [, customer, amount] = parseLine(line);
    // FIXME: amounts like 0.1 + 0.2 drift in floating point; rounding each line to cents should be enough.
    const cents = Math.round(Number(amount) * 100);
    if (!amount || !Number.isFinite(cents)) continue; // a line without a number (a note, a subtotal) is not an invoice
    totals.set(customer, (totals.get(customer) ?? 0) + cents);
  }
  return totals;
}
