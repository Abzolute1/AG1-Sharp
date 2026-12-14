import { parseLine } from './csv.mjs';
import { parseAmount } from './money.mjs';
import { rateOf } from './rates.mjs';
import { roundHalfEven } from './round.mjs';

// The entries of a ledger file. See SPEC.md, "Ledger file".
export function loadLedger(text) {
  const entries = [];
  for (const line of text.split(/\r?\n/).slice(1)) {
    if (line.trim() === '') continue;
    const [date, payee, category, amount] = parseLine(line);
    if (!amount) continue; // a note
    const { code, value } = parseAmount(amount);
    if (!Number.isFinite(value)) continue; // no number: a note
    entries.push({ date, payee, category, cents: roundHalfEven(value * rateOf(code) * 100) });
  }
  return entries;
}
