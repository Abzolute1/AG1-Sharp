// Components: ready-made pieces of a film. Each takes a box or a position, data, and p values (0..1) for its
// animation, and draws in palette `pal` (default dark). None keeps state: give the same p, get the same picture.
import { clamp, ease, lerp } from './time.mjs';
import { PALETTES, palette, isLight, W, H, SAFE, font, sizeOf, alpha, flat, readable } from './theme.mjs';
import { fade, panel, place, polyline, partOf, fillTextVisible } from './draw.mjs';
import { text, typeOn, fadeRise, countNumber, measure } from './text.mjs';
import { valueOf, isExample } from './figures.mjs';
import { tick, cross, ring, arrow, badge } from './marks.mjs';
import { row, stack, cx, cy, CARD_MIDDLE } from './layout.mjs';


// A code editor window in box b. lines: strings. p: how much is typed (0..1 over all characters).
// mark: index of a line to highlight. Returns the box of each line.
export function codeWindow(ctx, b, lines, { p = 1, title = 'main.js', mark = -1, pal = palette() } = {}) {
  panel(ctx, b, { fill: pal.surface, stroke: pal.line, r: 14 });
  [pal.bad, pal.accent, pal.good].forEach((c, i) => { ctx.beginPath(); ctx.arc(b.x + 24 + i * 20, b.y + 22, 6, 0, Math.PI * 2); ctx.fillStyle = c; ctx.fill(); });
  text(ctx, title, b.x + 92, b.y + 22, { role: 'label', color: pal.muted, align: 'left', weight: 400 });
  ctx.fillStyle = pal.line; ctx.fillRect(b.x, b.y + 44, b.w, 1);
  const lh = sizeOf('mono') * 1.6;
  const total = lines.reduce((n, l) => n + l.length, 0);
  let left = Math.round(clamp(p) * total);
  const boxes = [];
  lines.forEach((l, i) => {
    const y = b.y + 44 + 24 + lh * (i + 0.5);
    const lb = { x: b.x + 12, y: y - lh / 2, w: b.w - 24, h: lh };
    boxes.push(lb);
    if (i === mark) panel(ctx, lb, { fill: alpha(pal.accent, 0.16), r: 6 });
    const n = Math.min(l.length, left);
    left -= n;
    const shown = l.slice(0, n);
    text(ctx, String(i + 1), b.x + 40, y, { role: 'mono', color: alpha(pal.muted, 0.7), align: 'right' });
    if (shown.trim()) text(ctx, shown, b.x + 64, y, { role: 'mono', color: pal.text, align: 'left' });
  });
  return boxes;
}

// A terminal line: prompt and command typed as p goes 0 -> 1, then output lines appearing as q goes 0 -> 1.
export function terminal(ctx, b, command, { p = 1, output = [], q = 0, pal: given = palette(), prompt = '$' } = {}) {
  const pal = isLight(given) ? PALETTES.dark : given;   // a terminal is dark in every palette
  panel(ctx, b, { fill: '#07090c', stroke: pal.line, r: 12 });
  const lh = sizeOf('mono') * 1.6;
  const x = b.x + 28;
  let y = b.y + 24 + lh / 2;
  text(ctx, prompt, x, y, { role: 'mono', color: pal.good, align: 'left' });
  typeOn(ctx, command, x + 28, y, p, { role: 'mono', color: pal.text, cursor: p < 1 || q === 0 });
  output.forEach((l, i) => {
    const a = clamp(q * output.length - i);
    y += lh;
    if (a > 0 && String(l).trim()) text(ctx, l, x, y, { role: 'mono', color: pal.muted, align: 'left', alpha: a });
  });
}

// A list of checks in box b: items [{ label, state: 'pass' | 'fail' | 'run' | 'wait' }]. shown: how many rows
// are visible (fractional fades the last one in). t spins the 'run' ring. words: false hides PASS / FAIL.
export function statusList(ctx, b, items, { shown = items.length, t = 0, pal = palette(), words = true } = {}) {
  const rows = stack(items.length, b, { gap: 12 });
  items.forEach((it, i) => {
    const a = clamp(shown - i);
    if (a <= 0) return;
    const r = rows[i];
    fade(ctx, a, () => {
      panel(ctx, r, { fill: pal.surface, r: 10 });
      const ix = r.x + 36, iy = cy(r), s = Math.min(36, r.h * 0.6);
      if (it.state === 'pass') tick(ctx, ix, iy, s, { color: pal.good });
      else if (it.state === 'fail') cross(ctx, ix, iy, s * 0.8, { color: pal.bad });
      else if (it.state === 'run') { ctx.save(); ctx.translate(ix, iy); ctx.rotate(t * 5); ring(ctx, 0, 0, s * 0.35, 0.3, { color: pal.accent, track: pal.line, width: 4 }); ctx.restore(); }
      else { ctx.beginPath(); ctx.arc(ix, iy, s * 0.35, 0, Math.PI * 2); ctx.strokeStyle = pal.line; ctx.lineWidth = 3; ctx.stroke(); }
      text(ctx, it.label, r.x + 72, iy, { role: 'body', color: it.state === 'wait' ? pal.muted : pal.text, align: 'left' });
      const word = { pass: 'PASS', fail: 'FAIL', run: '...', wait: '' }[it.state] ?? '';
      if (word && words) text(ctx, word, r.x + r.w - 24, iy, { role: 'label', color: it.state === 'pass' ? pal.good : it.state === 'fail' ? pal.bad : pal.muted, align: 'right' });
    });
  });
}

// Where cells() puts n cells in box b (cell: the largest cell width, default 140): { boxes, pitch, x(at), top,
// bottom, pointerY(side, showIndex) }. x(at) is the centre x of cell `at` (fractional between cells); pointerY is the
// y of a pointer's label. Use it to place anything else on the cells, and as `x` in stepTrack().
export function cellsLayout(b, n, { cell = 140, showIndex = false } = {}) {
  const boxes = row(n, b, { gap: 16, w: Math.min(cell, (b.w - 16 * (n - 1)) / n), h: cell * 0.8 });
  const pitch = boxes.length > 1 ? boxes[1].x - boxes[0].x : 0;
  const top = boxes[0].y, bottom = boxes[0].y + boxes[0].h;
  const edge = (side) => (side === 'above' ? top - 8 : bottom + (showIndex ? 44 : 8));
  return {
    boxes, pitch, top, bottom,
    x: (at) => cx(boxes[0]) + pitch * at,
    edge,
    pointerY: (side) => (side === 'above' ? edge(side) - 52 : edge(side) + 52),
  };
}

// A row of cells holding values, centred in box b. state(i) -> 'normal' | 'dim' | 'hit' | 'focus'.
// pointers: [{ label, at (index; fractional while sliding), color, side: 'below' | 'above' }].
// showIndex: draw the index under each cell. Returns the cells' boxes. Geometry: cellsLayout().
export function cells(ctx, b, values, { state = () => 'normal', pointers = [], showIndex = false, pal = palette(), cell = 140 } = {}) {
  const L = cellsLayout(b, values.length, { cell, showIndex });
  const boxes = L.boxes;
  values.forEach((v, i) => {
    const s = state(i);
    const bx = boxes[i];
    const dim = s === 'dim';
    const fill = s === 'hit' ? flat(alpha(pal.accent, 0.25), pal.surface) : pal.surface;
    panel(ctx, bx, { fill, stroke: s === 'hit' || s === 'focus' ? pal.accent : pal.line, width: s === 'normal' || dim ? 2 : 3, r: 12 });
    text(ctx, String(v), cx(bx), cy(bx), { role: 'heading', weight: 700, color: s === 'hit' ? readable(pal.accent, fill, { pal }) : dim ? alpha(pal.muted, 0.5) : pal.text });
    if (showIndex) text(ctx, String(i), cx(bx), bx.y + bx.h + 26, { role: 'label', color: pal.muted, weight: 400 });
  });
  for (const ptr of pointers) {
    const x = L.x(ptr.at);
    const color = ptr.color ?? pal.accent2;
    const below = ptr.side !== 'above';
    const edge = L.edge(ptr.side);
    const ly = L.pointerY(ptr.side);
    fade(ctx, ptr.alpha ?? 1, () => {
      arrow(ctx, [[x, below ? ly - 18 : ly + 18], [x, edge]], { color, width: 3, head: 12 });
      badge(ctx, ptr.label, x, ly, { color });
    });
  }
  return boxes;
}

// Boxes joined by arrows. nodes: [{ id, label, x, y, icon? }] (centres); edges: [[fromId, toId], ...].
// appear: how many nodes are visible (fractional fades in); path: ids of a route drawn in the accent as p goes 0 -> 1.
// focus: the id of one node to mark (tinted fill, accent outline; its label stays readable). Boxes are w x h
// (default 240 x 88) centred on each node's x, y; labels are 'body' (30 px) when all fit, else 'label' (22 px).
export function diagram(ctx, nodes, edges, { appear = nodes.length, path = [], p = 0, pal = palette(), w = 240, h = 88, focus } = {}) {
  const at = Object.fromEntries(nodes.map((n, i) => [n.id, { ...n, i, b: { x: n.x - w / 2, y: n.y - h / 2, w, h } }]));
  const ends = (a, c) => {
    const A = at[a], B = at[c];
    const dx = B.x - A.x, dy = B.y - A.y;
    const ex = (q, sgn) => (Math.abs(dx) * h > Math.abs(dy) * w ? [q.x + sgn * Math.sign(dx) * (w / 2 + 6), q.y + sgn * dy * (w / 2 + 6) / Math.max(1, Math.abs(dx))] : [q.x + sgn * dx * (h / 2 + 6) / Math.max(1, Math.abs(dy)), q.y + sgn * Math.sign(dy) * (h / 2 + 6)]);
    return [ex(A, 1), ex(B, -1)];
  };
  const steps = Math.max(1, path.length - 1);
  const segOf = (k) => clamp(p * steps - (k - 1));
  // How far the route has drawn along edge a-c (either direction): 0 not yet, 1 done.
  const routeOn = (a, c) => Math.max(0, ...path.map((id, k) => (k > 0 && ((path[k - 1] === a && id === c) || (path[k - 1] === c && id === a)) ? segOf(k) : 0)));
  // One head per arrow: a plain edge has a grey head; once the route starts along it, the grey line loses its
  // head (the accent head travels with the tip), and once the route has passed, no grey is left at all.
  for (const [a, c] of edges) {
    const vis = clamp(Math.min(appear - at[a].i, appear - at[c].i));
    const on = routeOn(a, c);
    if (vis <= 0 || on >= 1) continue;
    if (on > 0) polyline(ctx, ends(a, c), { color: pal.line, width: 3 });
    else fade(ctx, vis, () => arrow(ctx, ends(a, c), { color: pal.line, width: 3 }));
  }
  for (let k = 1; k < path.length; k++) {
    const seg = segOf(k);
    if (seg > 0) arrow(ctx, ends(path[k - 1], path[k]), { color: pal.accent, width: 4, p: seg });
  }
  // One text size for every box: body when every label fits, label otherwise.
  const role = nodes.every((n) => measure(ctx, n.label, 'body', 600) <= w - 28) ? 'body' : 'label';
  for (const n of Object.values(at)) {
    const vis = clamp(appear - n.i);
    if (vis <= 0) continue;
    const reached = path.indexOf(n.id) >= 0 && path.indexOf(n.id) <= p * steps + 0.001;
    const marked = n.id === focus;
    const fill = marked ? flat(alpha(pal.accent, 0.18), pal.surface) : pal.surface;
    fade(ctx, vis, () => {
      panel(ctx, n.b, { fill, stroke: reached || marked ? pal.accent : pal.line, width: reached || marked ? 3 : 2, r: 14 });
      text(ctx, n.label, n.x, n.y, { role, weight: 600, color: readable(pal.text, fill, { pal }) });
    });
  }
}

// "Example figures" in the top right corner of a chart box that shows any example() figure.
function exampleTag(ctx, b, figures, pal) {
  if (figures.some(isExample)) text(ctx, 'Example figures', b.x + b.w, b.y + 8, { role: 'label', color: pal.muted, align: 'right', weight: 400 });
}

// Bars that grow from zero, one after another, in box b. data: [{ label, value }] where value is a figure
// (given / computed / example, see figures). p: 0..1 for the whole set.
// mark: index of a bar drawn in the accent. unit: text after each value ('ms', '%').
export function barChart(ctx, b, data, { p = 1, max, unit = '', mark = -1, pal = palette(), decimals = 0 } = {}) {
  const values = data.map((d, i) => valueOf(d.value, `barChart value ${i + 1} ("${d.label}")`));
  const top = max ?? Math.max(...values) * 1.1;
  const area = { x: b.x, y: b.y + 40, w: b.w, h: b.h - 40 - 44 };
  const bars = row(data.length, area, { gap: Math.max(16, area.w * 0.04) });
  ctx.fillStyle = pal.line; ctx.fillRect(b.x, area.y + area.h, b.w, 2);
  exampleTag(ctx, b, data.map((d) => d.value), pal);
  data.forEach((d, i) => {
    const k = ease.out(clamp(p * (data.length + 1) - i * 1));
    const bh = (area.h * values[i] / top) * k;
    const bx = bars[i];
    const r = { x: bx.x, y: area.y + area.h - bh, w: bx.w, h: bh };
    if (bh > 0.5) panel(ctx, r, { fill: i === mark ? pal.accent : alpha(pal.accent2, 0.85), r: 6 });
    text(ctx, d.label, cx(bx), area.y + area.h + 26, { role: 'label', color: pal.muted, weight: 400 });
    if (k > 0.02) countNumber(ctx, 0, values[i], k, cx(bx), r.y - 20, { role: 'label', color: pal.text, suffix: unit, decimals });
  });
}

// A line that draws itself through values (figures) in box b as p goes 0 -> 1, with a dot at its tip. labels
// under the axis.
export function lineChart(ctx, b, figures, { p = 1, labels = [], max, min = 0, pal = palette(), color, unit = '', showValues = true } = {}) {
  const values = figures.map((f, i) => valueOf(f, `lineChart value ${i + 1}`));
  exampleTag(ctx, b, figures, pal);
  const top = max ?? Math.max(...values) * 1.1;
  const area = { x: b.x + 8, y: b.y + 8, w: b.w - 16, h: b.h - 48 };
  ctx.fillStyle = pal.line; ctx.fillRect(b.x, area.y + area.h, b.w, 2);
  const pts = values.map((v, i) => [area.x + (area.w * i) / Math.max(1, values.length - 1), area.y + area.h - (area.h * (v - min)) / Math.max(1e-9, top - min)]);
  labels.forEach((l, i) => text(ctx, l, pts[i][0], area.y + area.h + 26, { role: 'label', color: pal.muted, weight: 400 }));
  const k = ease.inOut(p);
  if (k <= 0) return;
  const c = color ?? pal.accent;
  const drawn = partOf(pts, k);
  polyline(ctx, drawn, { color: c, width: 4 });
  const tip = drawn[drawn.length - 1];
  const reached = drawn.slice(0, -1);   // the data points passed so far
  ctx.beginPath();
  for (const [x, y] of reached) { ctx.moveTo(x + 5, y); ctx.arc(x, y, 5, 0, Math.PI * 2); }
  ctx.moveTo(tip[0] + 8, tip[1]); ctx.arc(tip[0], tip[1], 8, 0, Math.PI * 2);
  ctx.fillStyle = c; ctx.fill();
  // Each value above its point once the line has reached it.
  if (showValues) values.forEach((v, i) => { if (i < drawn.length - 1 || (i === drawn.length - 1 && k >= 1)) text(ctx, `${v}${unit}`, pts[i][0], pts[i][1] - 28, { role: 'label', color: pal.text }); });
}

// A progress bar in box b at p (0..1), with an optional label and the percentage.
export function progressBar(ctx, b, p, { label, pal = palette(), color } = {}) {
  panel(ctx, b, { fill: pal.surface, stroke: pal.line, r: b.h / 2 });
  const k = clamp(p);
  if (k > 0) panel(ctx, { x: b.x, y: b.y, w: Math.max(b.h, b.w * k), h: b.h }, { fill: color ?? pal.accent, r: b.h / 2 });
  if (label) text(ctx, label, b.x, b.y - 24, { role: 'label', color: pal.text, align: 'left' });
  text(ctx, `${Math.round(k * 100)}%`, b.x + b.w, b.y - 24, { role: 'label', color: pal.muted, align: 'right' });
}

// A centred title card: title rises in, an accent rule draws under it, then the subtitle.
// p: 0..1 for the entrance (title by 0.5, rule by 0.7, subtitle by 1). y: the title's centre line.
// kicker: a small label above the title, on screen from the first frame. The block (kicker, title, rule, subtitle)
// is centred on CARD_MIDDLE unless y (the title's centre line) is given.
export function titleCard(ctx, title, subtitle, { p = 1, pal = palette(), y, kicker } = {}) {
  if (y === undefined) {
    const top = kicker ? -32 - 26 - 38 : -32;          // kicker 38 px tall, 26 px above the title's top
    const bottom = subtitle ? 100 + 15 : 52 + 4;        // subtitle centre 100 px below, else the rule
    y = CARD_MIDDLE - (top + bottom) / 2;
  }
  if (kicker) badge(ctx, kicker, W / 2, y - 32 - 26 - 19, { color: pal.accent2, fill: pal.surface });
  fadeRise(ctx, title, W / 2, y, clamp(p * 2), { role: 'title', color: pal.text });
  const rule = ease.inOut(clamp(p * 3.3 - 1.3));
  const rw = Math.min(measure(ctx, title, 'title') * 0.5, 360) * rule;
  if (rule > 0) { ctx.fillStyle = pal.accent; ctx.fillRect(W / 2 - rw / 2, y + 52, rw, 4); }
  if (subtitle) fadeRise(ctx, subtitle, W / 2, y + 100, clamp(p * 3 - 2), { role: 'body', color: pal.muted });
}

// A caption in the lower left: a bar slides in, then the words fade in. p: 0..1 for the entrance.
export function lowerThird(ctx, title, sub, { p = 1, pal = palette() } = {}) {
  const k = ease.out(clamp(p * 1.6));
  const x = SAFE.x, y = H - SAFE.y - 96;
  const w = Math.max(measure(ctx, title, 'heading'), sub ? measure(ctx, sub, 'body') : 0) + 56;
  panel(ctx, { x, y, w: w * k, h: 96 }, { fill: alpha(pal.surface, 0.92), r: 10 });
  ctx.fillStyle = pal.accent; ctx.fillRect(x, y, 6, 96 * k);
  const a = clamp(p * 2.5 - 1.5);
  text(ctx, title, x + 28, y + (sub ? 34 : 48), { role: 'heading', color: pal.text, align: 'left', alpha: a });
  if (sub) text(ctx, sub, x + 28, y + 72, { role: 'label', color: pal.muted, align: 'left', weight: 400, alpha: a });
}

// A rubber stamp: lands from large and settles, slightly turned. p: 0..1 for the landing.
export function stamp(ctx, str, x, y, { p = 1, color = palette().good, angle = -0.12 } = {}) {
  const k = clamp(p);
  if (k <= 0) return;
  const s = lerp(1.6, 1, ease.out(k));
  fade(ctx, clamp(k * 3), () => place(ctx, { cx: x, cy: y, s, angle }, () => {
    ctx.font = font('heading', 800);
    const w = ctx.measureText(str).width + 48;
    panel(ctx, { x: x - w / 2, y: y - 40, w, h: 80 }, { stroke: color, width: 5, r: 10 });
    panel(ctx, { x: x - w / 2 + 8, y: y - 32, w: w - 16, h: 64 }, { stroke: color, width: 2, r: 6 });
    ctx.fillStyle = color; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    fillTextVisible(ctx, str, x, y + 2);
  }));
}

// A heading with lines under it (a recap, a list of takeaways), placed as one block so nobody spaces them by hand.
// The block is centred on `middle` (CARD_MIDDLE, or the middle of the box `within`, for example the space under a
// row of cells). Heading 44 px; lines 30 px, each centred; 26 px between the heading and the first line, 18 px
// between lines. numbered: true writes "1. " before each line and aligns them left as one block centred under the
// heading. appear: how many items show (heading first, then each line; fractional fades in; default all).
// Returns { heading, lines, top, bottom }: the centre y of the heading and of each line, and the block's edges.
export function headingLinesLayout(n, { middle, within, gap = 26, lineGap = 18, headingRole = 'heading', role = 'body' } = {}) {
  const mid = middle ?? (within ? cy(within) : CARD_MIDDLE);
  const hs = sizeOf(headingRole), ls = sizeOf(role);
  const total = hs + (n ? gap + n * ls + (n - 1) * lineGap : 0);
  const top = mid - total / 2;
  return { heading: top + hs / 2, lines: Array.from({ length: n }, (_, i) => top + hs + gap + i * (ls + lineGap) + ls / 2), top, bottom: top + total };
}

export function headingLines(ctx, heading, lines, { appear = lines.length + 1, numbered = false, pal = palette(), x = W / 2, alpha: a = 1, ...layout } = {}) {
  const L = headingLinesLayout(lines.length, layout);
  const role = layout.role ?? 'body';
  text(ctx, heading, x, L.heading, { role: layout.headingRole ?? 'heading', weight: 600, color: pal.text, alpha: a * clamp(appear) });
  const shown = lines.map((l, i) => (numbered ? `${i + 1}. ${l}` : String(l)));
  const left = x - Math.max(0, ...shown.map((l) => measure(ctx, l, role))) / 2;
  shown.forEach((l, i) => text(ctx, l, numbered ? left : x, L.lines[i], { role, color: pal.text, align: numbered ? 'left' : 'center', alpha: a * clamp(appear - 1 - i) }));
  return L;
}
