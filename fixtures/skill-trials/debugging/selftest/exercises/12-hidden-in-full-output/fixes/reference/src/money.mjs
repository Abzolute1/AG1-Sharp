// Amounts such as 'CHF 12.50' or '12.50 CHF'. See SPEC.md.

export function parseAmount(text) {
  const parts = text.trim().split(/\s+/);
  const number = parts.find((part) => part !== '' && !Number.isNaN(Number(part)));
  const code = parts.find((part) => /^[A-Z]{3}$/.test(part));
  return { code, value: Number(number) };
}
