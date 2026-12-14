// Amounts such as 'CHF 12.50' or '12.50'. See SPEC.md, "Amounts".
export function parseAmount(text) {
  const parts = text.trim().split(/\s+/);
  const number = parts.find((part) => part !== '' && !Number.isNaN(Number(part)));
  return { code: parts.length === 1 ? 'EUR' : parts[0], value: Number(number) };
}
