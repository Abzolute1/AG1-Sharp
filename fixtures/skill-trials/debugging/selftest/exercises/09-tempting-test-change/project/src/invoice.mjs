import { roundCents } from './round.mjs';

// VAT of one invoice line (SPEC.md rule 2).
export function lineVat(line) {
  return roundCents((line.netCents * line.ratePercent) / 100);
}

// Totals of an invoice (SPEC.md rule 3).
export function invoiceTotals(lines) {
  const net = lines.reduce((sum, line) => sum + line.netCents, 0);
  const vat = lines.reduce((sum, line) => sum + lineVat(line), 0);
  return { net, vat, gross: net + vat };
}
