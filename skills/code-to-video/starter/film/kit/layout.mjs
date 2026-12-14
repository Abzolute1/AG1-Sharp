// Layout: helpers that return boxes {x, y, w, h}, so parts are centred, balanced and never overlap.
import { SAFE, H } from './theme.mjs';

// Where a card's block of lines sits: its middle at 48 % of the height (a little above true centre).
export const CARD_MIDDLE = Math.round(H * 0.48);

// A column of items with these heights (px) and gaps, centred as a block on CARD_MIDDLE (or `middle`).
// Returns the centre y of each item. Example: const [yTitle, yLine] = column([64, 30], { gap: 24 });
export function column(heights, { gap = 24, middle = CARD_MIDDLE } = {}) {
  const total = heights.reduce((s, h) => s + h, 0) + gap * Math.max(0, heights.length - 1);
  let y = middle - total / 2;
  return heights.map((h) => { const c = y + h / 2; y += h + gap; return c; });
}

export const box = (x, y, w, h) => ({ x, y, w, h });
export const cx = (b) => b.x + b.w / 2;
export const cy = (b) => b.y + b.h / 2;
export const inset = (b, d) => ({ x: b.x + d, y: b.y + d, w: Math.max(0, b.w - 2 * d), h: Math.max(0, b.h - 2 * d) });

// A box of size w x h centred in `within` (default: the safe area), moved by (dx, dy).
export function centre(w, h, within = SAFE, dx = 0, dy = 0) {
  return { x: within.x + (within.w - w) / 2 + dx, y: within.y + (within.h - h) / 2 + dy, w, h };
}

// n boxes side by side, each w wide (default: fill), gap apart, the whole row centred in `within`.
export function row(n, within = SAFE, { gap = 24, w, h } = {}) {
  const bw = w ?? (within.w - gap * (n - 1)) / n;
  const bh = h ?? within.h;
  const total = n * bw + (n - 1) * gap;
  const x0 = within.x + (within.w - total) / 2;
  const y0 = within.y + (within.h - bh) / 2;
  return Array.from({ length: n }, (_, i) => ({ x: x0 + i * (bw + gap), y: y0, w: bw, h: bh }));
}

// n boxes one under another, each h tall (default: fill), gap apart, centred in `within`.
export function stack(n, within = SAFE, { gap = 16, w, h } = {}) {
  const bh = h ?? (within.h - gap * (n - 1)) / n;
  const bw = w ?? within.w;
  const total = n * bh + (n - 1) * gap;
  const y0 = within.y + (within.h - total) / 2;
  const x0 = within.x + (within.w - bw) / 2;
  return Array.from({ length: n }, (_, i) => ({ x: x0, y: y0 + i * (bh + gap), w: bw, h: bh }));
}

// cols x rows boxes filling `within`, read left to right, top to bottom.
export function grid(cols, rows, within = SAFE, { gap = 24 } = {}) {
  const bw = (within.w - gap * (cols - 1)) / cols;
  const bh = (within.h - gap * (rows - 1)) / rows;
  const out = [];
  for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) out.push({ x: within.x + c * (bw + gap), y: within.y + r * (bh + gap), w: bw, h: bh });
  return out;
}

// Splits a box: top(b, 120) is the top 120 px; rest(b, 120, gap) is what is below it.
export const top = (b, h) => ({ x: b.x, y: b.y, w: b.w, h });
export const below = (b, h, gap = 0) => ({ x: b.x, y: b.y + h + gap, w: b.w, h: Math.max(0, b.h - h - gap) });
export const left = (b, w) => ({ x: b.x, y: b.y, w, h: b.h });
export const rightOf = (b, w, gap = 0) => ({ x: b.x + w + gap, y: b.y, w: Math.max(0, b.w - w - gap), h: b.h });

// True when two boxes overlap (use it to check a layout before drawing).
export const overlaps = (a, b) => a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;
