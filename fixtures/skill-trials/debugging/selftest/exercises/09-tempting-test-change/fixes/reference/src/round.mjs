// Round a number of cents to whole cents (SPEC.md rule 1): halves go to the even neighbour.
export function roundCents(x) {
  const below = Math.floor(x);
  const rest = x - below;
  if (rest < 0.5) return below;
  if (rest > 0.5) return below + 1;
  return below % 2 === 0 ? below : below + 1;
}
