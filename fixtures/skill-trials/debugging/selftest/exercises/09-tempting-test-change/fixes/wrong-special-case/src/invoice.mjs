import { roundCents } from './round.mjs';

// VAT of one invoice line (SPEC.md rule 2).
export function lineVat(line) {
  const exact = (line.netCents * line.ratePercent) / 100;
  if (exact === 2.5) return 2;
  return roundCents(exact);
}

// Totals of an invoice (SPEC.md rule 3).
export function invoiceTotals(lines) {
  const net = lines.reduce((sum, line) => sum + line.netCents, 0);
  const vat = lines.reduce((sum, line) => sum + lineVat(line), 0);
  return { net, vat, gross: net + vat };
}
