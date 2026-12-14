// Tax of one cart line, in cents (SPEC.md, lineTax).
export function lineTax(line, rate) {
  return Math.round(line.priceCents * line.qty * rate);
}
