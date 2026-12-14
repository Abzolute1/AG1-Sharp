import { wrap } from './wrap.mjs';

// A text box (SPEC.md, box).
export function box(text, width) {
  const inner = width - 4;
  const border = `+${'-'.repeat(width - 2)}+`;
  const body = wrap(text, inner).map((line) => `| ${line.padEnd(inner)} |`);
  return `${[border, ...body, border].join('\n')}\n`;
}
