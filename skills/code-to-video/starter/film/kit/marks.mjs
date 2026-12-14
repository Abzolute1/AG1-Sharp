// Marks and icons, drawn from simple strokes so they read at a glance. Every one takes a centre (x, y) and a size s
// in px; p (0..1) draws it on where that makes sense.
import { clamp, ease } from './time.mjs';
import { palette, font, sizeOf, readable } from './theme.mjs';
import { fade, polyline, partOf, panel, fillTextVisible } from './draw.mjs';

const unit = (x, y, s, pts) => pts.map(([a, b]) => [x + a * s, y + b * s]);

// A tick (two straight strokes), drawn on as p goes 0 -> 1.
export function tick(ctx, x, y, s, { color = palette().good, width = Math.max(3, s * 0.1), p = 1 } = {}) {
  polyline(ctx, partOf(unit(x, y, s, [[-0.34, 0.02], [-0.1, 0.27], [0.36, -0.3]]), ease.out(p)), { color, width });
}

// A cross (two crossing strokes), the second after the first.
export function cross(ctx, x, y, s, { color = palette().bad, width = Math.max(3, s * 0.1), p = 1 } = {}) {
  const k = clamp(p);
  polyline(ctx, partOf(unit(x, y, s, [[-0.3, -0.3], [0.3, 0.3]]), clamp(k * 2)), { color, width });
  if (k > 0.5) polyline(ctx, partOf(unit(x, y, s, [[0.3, -0.3], [-0.3, 0.3]]), clamp(k * 2 - 1)), { color, width });
}

// A warning sign: a triangle with an exclamation mark.
export function warning(ctx, x, y, s, { color = palette().accent, width = Math.max(3, s * 0.08) } = {}) {
  polyline(ctx, unit(x, y, s, [[0, -0.42], [0.46, 0.38], [-0.46, 0.38], [0, -0.42]]), { color, width });
  polyline(ctx, unit(x, y, s, [[0, -0.14], [0, 0.12]]), { color, width });
  ctx.beginPath(); ctx.arc(x, y + 0.25 * s, width * 0.7, 0, Math.PI * 2); ctx.fillStyle = color; ctx.fill();
}

function head(ctx, from, to, size, color) {
  const a = Math.atan2(to[1] - from[1], to[0] - from[0]);
  ctx.beginPath();
  ctx.moveTo(to[0], to[1]);
  ctx.lineTo(to[0] - size * Math.cos(a - 0.5), to[1] - size * Math.sin(a - 0.5));
  ctx.lineTo(to[0] - size * Math.cos(a + 0.5), to[1] - size * Math.sin(a + 0.5));
  ctx.closePath();
  ctx.fillStyle = color;
  ctx.fill();
}

// An arrow along points [[x, y], ...] (two points for a straight one), drawn on as p goes 0 -> 1, with its head
// at the tip. The line stops short of the last point by the head's length, so the head ends exactly there.
export function arrow(ctx, pts, { color = palette().text, width = 3, head: headSize, p = 1, dash } = {}) {
  const hs = headSize ?? Math.max(20, width * 6);   // a head that reads at video size
  const k = ease.inOut(p);
  if (k <= 0) return;
  const drawn = partOf(pts, k);
  const tip = drawn[drawn.length - 1];
  const prev = drawn.length > 1 ? drawn[drawn.length - 2] : pts[0];
  const len = Math.hypot(tip[0] - prev[0], tip[1] - prev[1]);
  const body = drawn.slice(0, -1);
  if (len > 0) {
    const back = Math.min(len, hs * 0.8);
    body.push([tip[0] - ((tip[0] - prev[0]) / len) * back, tip[1] - ((tip[1] - prev[1]) / len) * back]);
  }
  polyline(ctx, body, { color, width, dash, cap: 'butt' });
  if (len > 0) head(ctx, prev, tip, hs, color);
}

// A line along points that draws itself on (no head).
export function drawOn(ctx, pts, p, opts = {}) {
  polyline(ctx, partOf(pts, ease.inOut(p)), { color: palette().text, ...opts });
}

// A ring that fills clockwise from the top as p goes 0 -> 1, over a faint track.
export function ring(ctx, x, y, r, p, { color = palette().accent, track = palette().line, width = 10 } = {}) {
  ctx.save();
  ctx.lineWidth = width; ctx.lineCap = 'round';
  ctx.beginPath(); ctx.arc(x, y, Math.max(0, r), 0, Math.PI * 2); ctx.strokeStyle = track; ctx.stroke();
  const k = clamp(p);
  if (k > 0) { ctx.beginPath(); ctx.arc(x, y, Math.max(0, r), -Math.PI / 2, -Math.PI / 2 + k * Math.PI * 2); ctx.strokeStyle = color; ctx.stroke(); }
  ctx.restore();
}

// A pill with a short label, centred at (x, y). Returns its box.
export function badge(ctx, str, x, y, { color = palette().accent, fill = palette().surface, role = 'label', textColor } = {}) {
  ctx.save();
  ctx.font = font(role);
  const w = ctx.measureText(String(str)).width + sizeOf(role) * 1.2;
  ctx.restore();
  const h = sizeOf(role) * 1.7;
  const b = { x: x - w / 2, y: y - h / 2, w, h };
  panel(ctx, b, { fill, stroke: color, width: 2, r: h / 2 });
  ctx.font = font(role); ctx.fillStyle = readable(textColor ?? color, fill); ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
  fillTextVisible(ctx, String(str), x, y + 1);
  return b;
}

// A label at `at` with a thin line to a dot at `target` ([x, y] each). p fades it in.
export function callout(ctx, str, target, at, { color = palette().accent2, p = 1 } = {}) {
  fade(ctx, clamp(p), () => {
    polyline(ctx, [target, at], { color, width: 2 });
    ctx.beginPath(); ctx.arc(target[0], target[1], 5, 0, Math.PI * 2); ctx.fillStyle = color; ctx.fill();
    badge(ctx, str, at[0], at[1], { color });
  });
}

// Icons in a unit square (-0.5..0.5), stroked. Names: file, folder, gear, search, lock, user, clock, play.
const ICONS = {
  file(ctx) {
    path(ctx, [[-0.3, -0.42], [0.12, -0.42], [0.3, -0.24], [0.3, 0.42], [-0.3, 0.42]], true); ctx.stroke();
    path(ctx, [[0.12, -0.42], [0.12, -0.24], [0.3, -0.24]]); ctx.stroke();
    for (const yy of [-0.04, 0.12, 0.28]) { path(ctx, [[-0.17, yy], [0.17, yy]]); ctx.stroke(); }
  },
  folder(ctx) {
    path(ctx, [[-0.44, -0.3], [-0.14, -0.3], [-0.04, -0.19], [0.44, -0.19], [0.44, 0.33], [-0.44, 0.33]], true); ctx.stroke();
    path(ctx, [[-0.44, -0.08], [0.44, -0.08]]); ctx.stroke();
  },
  gear(ctx) {
    const pts = [];
    for (let i = 0; i < 32; i++) {
      const a = (i + 0.5) * (Math.PI * 2 / 32);
      const r = Math.floor(i / 2) % 2 === 0 ? 0.43 : 0.32;
      pts.push([Math.cos(a) * r, Math.sin(a) * r]);
    }
    path(ctx, pts, true); ctx.stroke();
    ctx.beginPath(); ctx.arc(0, 0, 0.13, 0, Math.PI * 2); ctx.stroke();
  },
  search(ctx) {
    ctx.beginPath(); ctx.arc(-0.08, -0.08, 0.25, 0, Math.PI * 2); ctx.stroke();
    ctx.save(); ctx.lineWidth *= 1.6; path(ctx, [[0.11, 0.11], [0.38, 0.38]]); ctx.stroke(); ctx.restore();
  },
  lock(ctx) {
    ctx.beginPath(); ctx.roundRect(-0.3, -0.04, 0.6, 0.44, 0.06); ctx.stroke();
    ctx.beginPath(); ctx.moveTo(-0.19, -0.04); ctx.lineTo(-0.19, -0.2); ctx.arc(0, -0.2, 0.19, Math.PI, 0); ctx.lineTo(0.19, -0.04); ctx.stroke();
    ctx.beginPath(); ctx.arc(0, 0.15, 0.05, 0, Math.PI * 2); ctx.fill();
  },
  user(ctx) {
    ctx.beginPath(); ctx.arc(0, -0.17, 0.15, 0, Math.PI * 2); ctx.stroke();
    ctx.beginPath(); ctx.arc(0, 0.42, 0.32, Math.PI, Math.PI * 2); ctx.closePath(); ctx.stroke();
  },
  clock(ctx) {
    ctx.beginPath(); ctx.arc(0, 0, 0.4, 0, Math.PI * 2); ctx.stroke();
    path(ctx, [[0, -0.25], [0, 0], [0.17, 0.1]]); ctx.stroke();
  },
  play(ctx) {
    ctx.beginPath(); ctx.arc(0, 0, 0.4, 0, Math.PI * 2); ctx.stroke();
    path(ctx, [[-0.1, -0.17], [0.2, 0], [-0.1, 0.17]], true); ctx.fill();
  },
};
function path(ctx, pts, close = false) {
  ctx.beginPath();
  ctx.moveTo(pts[0][0], pts[0][1]);
  for (let i = 1; i < pts.length; i++) ctx.lineTo(pts[i][0], pts[i][1]);
  if (close) ctx.closePath();
}
export const ICON_NAMES = Object.keys(ICONS);

// One of the icons, centred at (x, y), s px across.
export function icon(ctx, name, x, y, s, { color = palette().text, width = 3 } = {}) {
  const draw = ICONS[name];
  if (!draw) throw new Error(`icon "${name}" does not exist; use one of ${ICON_NAMES.join(', ')}`);
  ctx.save();
  ctx.translate(x, y);
  ctx.scale(Math.max(1, s), Math.max(1, s));
  ctx.lineWidth = width / Math.max(1, s);
  ctx.lineCap = 'round'; ctx.lineJoin = 'round';
  ctx.strokeStyle = color; ctx.fillStyle = color;
  draw(ctx);
  ctx.restore();
}
