// Round a number of cents to whole cents (SPEC.md rule 1).
export function roundCents(x) {
  return Math.ceil(x - 0.5);
}
