// One line of comma-separated values. See SPEC.md, "Ledger file".
export function parseLine(line) {
  return line.split(',').map((field) => field.trim());
}
