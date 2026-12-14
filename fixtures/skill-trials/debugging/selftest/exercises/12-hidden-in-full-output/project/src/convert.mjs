import { parseAmount } from './money.mjs';
import { rateOf } from './rates.mjs';

// An amount in euros, rounded to cents. See SPEC.md.
export function toEur(text) {
  const { code, value } = parseAmount(text);
  return Math.round(value * rateOf(code) * 100) / 100;
}
