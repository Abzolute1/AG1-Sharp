import { getRate } from './rates.mjs';

// Convert through the euro (SPEC.md rule 3).
export function convert(amount, from, to) {
  const value = (amount / getRate(from)) * getRate(to);
  return Math.round(value * 100) / 100;
}
