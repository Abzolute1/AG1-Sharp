// One line of comma-separated values. See SPEC.md.
export function parseLine(line) {
  return line.split(',').map((field) => field.trim());
}
