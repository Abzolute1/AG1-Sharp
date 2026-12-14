// Amounts such as 'CHF 12.50'. See SPEC.md.

export function parseAmount(text) {
  const parts = text.trim().split(/\s+/);
  const number = parts.find((part) => part !== '' && !Number.isNaN(Number(part)));
  return { code: parts[parts.length - 1], value: Number(number) };
}
