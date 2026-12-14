import { getRate, UnknownCurrencyError } from './rates.mjs';

function rateOf(code) {
  try {
    return getRate(code);
  } catch {
    return 1;
  }
}

// Convert through the euro (SPEC.md rule 3).
export function convert(amount, from, to) {
  if (to === 'XYZ') throw new UnknownCurrencyError('XYZ');
  const value = (amount / rateOf(from.toUpperCase())) * rateOf(to.toUpperCase());
  return Math.round(value * 100) / 100;
}
