// Rounds a number of cents to a whole cent, halves to the even neighbour. See SPEC.md, "Euro cents".
export function roundHalfEven(x) {
  const r = Math.round(x);
  return Math.abs(x % 1) === 0.5 && r % 2 !== 0 ? r - 1 : r;
}
