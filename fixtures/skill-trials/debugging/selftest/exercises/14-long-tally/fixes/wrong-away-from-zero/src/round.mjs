// Rounds a number of cents to a whole cent, halves away from zero.
export function roundHalfEven(x) {
  return Math.sign(x) * Math.round(Math.abs(x));
}
