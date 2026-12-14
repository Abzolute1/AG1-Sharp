// Text: placed, wrapped, typed on, faded in, counted, highlighted. Text that must be read does not move.
import { clamp, ease } from './time.mjs';
import { font, sizeOf, palette, alpha as tint } from './theme.mjs';
import { fade, fillTextVisible } from './draw.mjs';
import { valueOf, isFigure, isExample } from './figures.mjs';


function setText(ctx, { role = 'body', weight, color = palette().text, align = 'center', baseline = 'middle' }) {
  ctx.font = font(role, weight);
  ctx.fillStyle = color;
  ctx.textAlign = align;
  ctx.textBaseline = baseline;
}

// One line of text at (x, y). align: 'left' | 'center' | 'right'; baseline 'middle' by default.
export function text(ctx, str, x, y, opts = {}) {
  if (!String(str).trim()) return;
  fade(ctx, opts.alpha ?? 1, () => { setText(ctx, opts); fillTextVisible(ctx, String(str), x, y); });
}

// Width of str in a role, as the browser measures it.
export function measure(ctx, str, role = 'body', weight) {
  ctx.save();
  ctx.font = font(role, weight);
  const w = ctx.measureText(String(str)).width;
  ctx.restore();
  return w;
}

// Splits str into lines no wider than maxW.
export function wrap(ctx, str, maxW, role = 'body', weight) {
  const words = String(str).split(/\s+/).filter(Boolean);
  const lines = [];
  let line = '';
  for (const w of words) {
    const tryLine = line ? `${line} ${w}` : w;
    if (line && measure(ctx, tryLine, role, weight) > maxW) { lines.push(line); line = w; } else line = tryLine;
  }
  if (line) lines.push(line);
  return lines;
}

// Wrapped text inside box b. align 'left' | 'center' | 'right', valign 'top' | 'middle' | 'bottom'.
// Returns the box the text actually used.
export function textBox(ctx, str, b, opts = {}) {
  const { role = 'body', align = 'center', valign = 'middle', lineHeight = 1.3 } = opts;
  const size = sizeOf(role);
  const lines = wrap(ctx, str, b.w, role, opts.weight);
  const lh = size * lineHeight;
  const h = lines.length * lh;
  const y0 = valign === 'top' ? b.y : valign === 'bottom' ? b.y + b.h - h : b.y + (b.h - h) / 2;
  const x = align === 'left' ? b.x : align === 'right' ? b.x + b.w : b.x + b.w / 2;
  lines.forEach((l, i) => text(ctx, l, x, y0 + lh * (i + 0.5), { ...opts, align, baseline: 'middle' }));
  return { x: b.x, y: y0, w: b.w, h };
}

// Types str on: p = 0 shows nothing, p = 1 the whole text. A cursor blinks after the last letter while p < 1.
export function typeOn(ctx, str, x, y, p, opts = {}) {
  const s = String(str);
  const n = Math.round(clamp(p) * s.length);
  const shown = s.slice(0, n);
  const o = { align: 'left', ...opts };
  if (shown.trim()) text(ctx, shown, x, y, o);
  if (opts.cursor !== false && p < 1) {
    const w = shown ? measure(ctx, shown, o.role, o.weight) : 0;
    const size = sizeOf(o.role ?? 'body');
    fade(ctx, o.alpha ?? 1, () => { ctx.fillStyle = o.cursorColor ?? o.color ?? palette().text; ctx.fillRect(x + w + 3, y - size * 0.45, Math.max(2, size * 0.08), size * 0.9); });
  }
}

// Fades text in while it rises `rise` px into place; still once p = 1.
export function fadeRise(ctx, str, x, y, p, opts = {}, rise = 16) {
  const k = clamp(p);
  text(ctx, str, x, y + (1 - ease.out(k)) * rise, { ...opts, alpha: (opts.alpha ?? 1) * k });
}

// A plain number counting from `from` to `to` as p goes 0 -> 1 (the kit's charts use it on their own figures).
export function countNumber(ctx, from, to, p, x, y, opts = {}) {
  const v = from + (to - from) * clamp(p);
  const d = opts.decimals ?? 0;
  const s = `${opts.prefix ?? ''}${v.toFixed(d)}${opts.suffix ?? ''}`;
  text(ctx, s, x, y, opts);
}

// A figure counting up from `from` (a number, 0 by default) to the figure `to` as p goes 0 -> 1. `to` must be a
// figure (given / computed / example); an example() figure is shown with "(example)" after it.
// opts.decimals, opts.prefix, opts.suffix.
export function countUp(ctx, from, to, p, x, y, opts = {}) {
  const end = valueOf(to, 'countUp');
  const start = isFigure(from) ? from.value : from;
  countNumber(ctx, start, end, p, x, y, { ...opts, suffix: `${opts.suffix ?? ''}${isExample(to) ? ' (example)' : ''}` });
}

// A line of text with one word marked: a bar grows behind the word as p goes 0 -> 1.
export function highlight(ctx, str, word, x, y, p, opts = {}) {
  const s = String(str);
  const i = s.indexOf(word);
  const role = opts.role ?? 'body';
  const full = measure(ctx, s, role, opts.weight);
  const align = opts.align ?? 'center';
  const left = align === 'left' ? x : align === 'right' ? x - full : x - full / 2;
  if (i >= 0 && p > 0) {
    const wx = left + measure(ctx, s.slice(0, i), role, opts.weight);
    const ww = measure(ctx, word, role, opts.weight);
    const size = sizeOf(role);
    fade(ctx, opts.alpha ?? 1, () => {
      ctx.fillStyle = tint(opts.mark ?? palette().accent, 0.35);
      ctx.fillRect(wx - 4, y - size * 0.6, (ww + 8) * ease.out(p), size * 1.2);
    });
  }
  text(ctx, s, x, y, { ...opts, align });
}
