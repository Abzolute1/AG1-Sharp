// Amounts such as 'CHF 12.50', '12.50 CHF' or '12.50'. See SPEC.md, "Amounts".
export function parseAmount(text) {
  const parts = text.trim().split(/\s+/);
  const number = parts.find((part) => part !== '' && !Number.isNaN(Number(part)));
  const code = parts.find((part) => /^[A-Z]{3}$/.test(part)) ?? 'EUR';
  return { code, value: Number(number) };
}
