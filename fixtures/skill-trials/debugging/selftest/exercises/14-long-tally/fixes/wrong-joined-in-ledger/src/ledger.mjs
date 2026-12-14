import { parseLine } from './csv.mjs';
import { parseAmount } from './money.mjs';
import { rateOf } from './rates.mjs';
import { roundHalfEven } from './round.mjs';

// The entries of a ledger file. A payee may contain commas: the fields between the date and the last two are the payee.
export function loadLedger(text) {
  const entries = [];
  for (const line of text.split(/\r?\n/).slice(1)) {
    if (line.trim() === '') continue;
    const fields = parseLine(line);
    const date = fields[0];
    const amount = fields[fields.length - 1];
    const category = fields[fields.length - 2];
    const payee = fields.slice(1, -2).join(', ').replace(/"/g, '');
    if (!amount) continue;
    const { code, value } = parseAmount(amount);
    if (!Number.isFinite(value)) continue;
    entries.push({ date, payee, category, cents: roundHalfEven(value * rateOf(code) * 100) });
  }
  return entries;
}
