import { getRate } from './rates.mjs';

function rateOf(code) {
  try {
    return getRate(code);
  } catch {
    return 1;
  }
}

// Convert through the euro (SPEC.md rule 3).
export function convert(amount, from, to) {
  const value = (amount / rateOf(from)) * rateOf(to);
  return Math.round(value * 100) / 100;
}
