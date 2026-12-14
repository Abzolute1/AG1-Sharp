import { ledger } from './ledger.mjs';

// The report text. See SPEC.md.
export function report(text) {
  const totals = ledger(text.split(/\r?\n/));
  const out = [];
  let all = 0;
  for (const [customer, cents] of totals) {
    out.push(`${customer}: ${(cents / 100).toFixed(2)}`);
    all += cents;
  }
  out.push(`Total: ${(all / 100).toFixed(2)}`);
  return out.join('\n');
}
