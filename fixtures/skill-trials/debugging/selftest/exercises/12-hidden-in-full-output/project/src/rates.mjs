// Euro value of one unit of each currency. See SPEC.md.
const RATES = {
  EUR: 1,
  CHF: 1.06,
  USD: 0.92,
  GBP: 1.17,
  SEK: 0.088,
  NOK: 0.085,
  DKK: 0.134,
  JPY: 0.0061
};

export function rateOf(code) {
  if (Object.hasOwn(RATES, code)) return RATES[code];
  console.warn(`no rate for ${code}, using 1`);
  return 1;
}
