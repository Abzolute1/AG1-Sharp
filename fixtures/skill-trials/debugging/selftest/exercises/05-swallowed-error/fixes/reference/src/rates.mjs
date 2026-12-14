// Exchange rates: units of each currency that one euro buys (SPEC.md rule 2).
const RATES = {
  EUR: 1,
  USD: 1.1,
  GBP: 0.85,
  JPY: 160,
  CHF: 0.95,
};

export class UnknownCurrencyError extends Error {
  constructor(code) {
    super(`unknown currency ${code}`);
    this.name = 'UnknownCurrencyError';
    this.code = code;
  }
}

export function getRate(code) {
  const upper = String(code).toUpperCase();
  const rate = RATES[upper];
  if (rate === undefined) throw new UnknownCurrencyError(upper);
  return rate;
}
