// Drawing basics every other kit part uses. Opacity always multiplies (never assign ctx.globalAlpha directly), so
// a whole scene can be faded or cross-faded from outside.
import { clamp } from './time.mjs';

// Draws fn() at opacity a times the current opacity. Skips fn when a is 0.
export function fade(ctx, a, fn) {
  if (!(a > 0.001)) return;
  ctx.save();
  ctx.globalAlpha = clamp(ctx.globalAlpha * a);
  fn();
  ctx.restore();
}

// Draws fn() moved by (dx, dy), scaled by s around (cx, cy), rotated by angle (radians) around (cx, cy).
export function place(ctx, { dx = 0, dy = 0, s = 1, cx = 640, cy = 360, angle = 0 }, fn) {
  ctx.save();
  ctx.translate(cx + dx, cy + dy);
  if (angle) ctx.rotate(angle);
  if (s !== 1) ctx.scale(Math.max(0.0001, s), Math.max(0.0001, s));
  ctx.translate(-cx, -cy);
  fn();
  ctx.restore();
}

// fillText that skips text lying wholly outside the canvas (after the current transform), as the tests require:
// a scene pushed off the frame by a transition does not break the film.
export function fillTextVisible(ctx, str, x, y) {
  const s = String(str);
  if (!s.trim()) return;
  const m = /(\d*\.?\d+)px/.exec(ctx.font);
  const size = m ? Number(m[1]) : 10;
  const w = ctx.measureText(s).width;
  const left = ctx.textAlign === 'center' ? x - w / 2 : ctx.textAlign === 'right' || ctx.textAlign === 'end' ? x - w : x;
  const top = y - size * ({ top: 0, hanging: 0.1, middle: 0.5, alphabetic: 0.8, ideographic: 0.9, bottom: 1 }[ctx.textBaseline] ?? 0.8);
  const T = ctx.getTransform();
  const xs = [], ys = [];
  for (const [px, py] of [[left, top], [left + w, top], [left, top + size], [left + w, top + size]]) {
    xs.push(T.a * px + T.c * py + T.e); ys.push(T.b * px + T.d * py + T.f);
  }
  const cw = ctx.canvas ? ctx.canvas.width : 1280;
  const ch = ctx.canvas ? ctx.canvas.height : 720;
  if (Math.max(...xs) <= 0 || Math.min(...xs) >= cw || Math.max(...ys) <= 0 || Math.min(...ys) >= ch) return;
  ctx.fillText(s, x, y);
}

// A rounded-rectangle path (box = {x, y, w, h}).
export function rrectPath(ctx, b, r = 12) {
  ctx.beginPath();
  ctx.roundRect(b.x, b.y, Math.max(0, b.w), Math.max(0, b.h), Math.max(0, Math.min(r, b.w / 2, b.h / 2)));
}

// A filled and/or outlined rounded box.
export function panel(ctx, b, { fill, stroke, width = 2, r = 12 } = {}) {
  rrectPath(ctx, b, r);
  if (fill) { ctx.fillStyle = fill; ctx.fill(); }
  if (stroke) { ctx.strokeStyle = stroke; ctx.lineWidth = width; ctx.stroke(); }
}

// A polyline through points [[x, y], ...].
export function polyline(ctx, pts, { color, width = 3, cap = 'round', dash } = {}) {
  if (pts.length < 2) return;
  ctx.save();
  ctx.beginPath();
  ctx.moveTo(pts[0][0], pts[0][1]);
  for (let i = 1; i < pts.length; i++) ctx.lineTo(pts[i][0], pts[i][1]);
  ctx.strokeStyle = color; ctx.lineWidth = width; ctx.lineCap = cap; ctx.lineJoin = 'round';
  if (dash) ctx.setLineDash(dash);
  ctx.stroke();
  ctx.restore();
}

// The first fraction p (0..1) of a polyline, by length: for lines that draw themselves on.
export function partOf(pts, p) {
  const lens = [];
  let total = 0;
  for (let i = 1; i < pts.length; i++) { const l = Math.hypot(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1]); lens.push(l); total += l; }
  let left = clamp(p) * total;
  const out = [pts[0]];
  for (let i = 1; i < pts.length && left > 0; i++) {
    const l = lens[i - 1];
    if (left >= l) { out.push(pts[i]); left -= l; continue; }
    const k = l === 0 ? 0 : left / l;
    out.push([pts[i - 1][0] + (pts[i][0] - pts[i - 1][0]) * k, pts[i - 1][1] + (pts[i][1] - pts[i - 1][1]) * k]);
    left = 0;
  }
  return out;
}
