// Unit tests of the kit (starter/film/kit), without a browser:  node --test fixtures\skill-trials\code-to-video\selftest\kit.test.mjs
// Every part is drawn into a call-logging stand-in for the Canvas 2D context and must be deterministic (same
// arguments, same calls, whatever was drawn before), finite, and keep what it draws for a box inside that box.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as kit from '../../../../skills/code-to-video/starter/film/kit/index.mjs';
import * as k3 from '../../../../skills/code-to-video/starter/film/kit/3d.mjs';
import { cpSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

// A minimal logging context: records every call and assignment; measureText approximates width.
function logCtx() {
  const log = [];
  const st = { globalAlpha: 1, font: '10px sans-serif', textAlign: 'start', textBaseline: 'alphabetic', fillStyle: '#000', strokeStyle: '#000', lineWidth: 1, globalCompositeOperation: 'source-over' };
  const stack = [];
  let m = [1, 0, 0, 1, 0, 0];
  const mul = (a, b) => [a[0] * b[0] + a[2] * b[1], a[1] * b[0] + a[3] * b[1], a[0] * b[2] + a[2] * b[3], a[1] * b[2] + a[3] * b[3], a[0] * b[4] + a[2] * b[5] + a[4], a[1] * b[4] + a[3] * b[5] + a[5]];
  const fns = {
    save() { stack.push({ ...st, m }); },
    restore() { const s = stack.pop(); if (s) { m = s.m; delete s.m; Object.assign(st, s); } },
    translate(x, y) { m = mul(m, [1, 0, 0, 1, x, y]); },
    scale(x, y) { m = mul(m, [x, 0, 0, y, 0, 0]); },
    rotate(a) { m = mul(m, [Math.cos(a), Math.sin(a), -Math.sin(a), Math.cos(a), 0, 0]); },
    getTransform() { return { a: m[0], b: m[1], c: m[2], d: m[3], e: m[4], f: m[5] }; },
    measureText(s) { const size = Number((/(\d+)px/.exec(st.font) || [0, 10])[1]); return { width: String(s).length * size * 0.55 }; },
    createLinearGradient() { return { addColorStop() {} }; },
    createRadialGradient() { return { addColorStop() {} }; },
  };
  const ctx = new Proxy({}, {
    get(_, p) {
      if (p === 'canvas') return { width: 1280, height: 720 };
      if (p in st) return st[p];
      return (...a) => {
        for (const v of a.flat()) if (typeof v === 'number' && !Number.isFinite(v)) throw new Error(`${String(p)} got ${v}`);
        log.push(`${String(p)}(${a.map((v) => (typeof v === 'number' ? Math.round(v * 1000) / 1000 : typeof v === 'object' ? 'obj' : v)).join(',')})`);
        return fns[p] ? fns[p](...a) : undefined;
      };
    },
    set(_, p, v) {
      if (typeof v === 'number' && !Number.isFinite(v)) throw new Error(`${String(p)} = ${v}`);
      if (p === 'globalAlpha' && (v < 0 || v > 1)) throw new Error(`globalAlpha = ${v}`);
      st[p] = v; log.push(`${String(p)}=${typeof v === 'object' ? 'obj' : v}`); return true;
    },
  });
  return { ctx, log };
}

const pal = kit.PALETTES.dark;
const B = { x: 200, y: 150, w: 880, h: 400 };
// Every drawing part, at several p values.
const PARTS = {
  text: (c, p) => kit.text(c, 'Hello there', 640, 360, { alpha: p }),
  textBox: (c) => kit.textBox(c, 'A longer sentence that has to wrap inside its box nicely', { x: 300, y: 200, w: 300, h: 200 }),
  typeOn: (c, p) => kit.typeOn(c, 'npm test', 300, 300, p),
  fadeRise: (c, p) => kit.fadeRise(c, 'Rising', 640, 300, p),
  countUp: (c, p) => kit.countUp(c, 0, kit.given(42, 'test'), p, 640, 300, { suffix: ' ms' }),
  highlight: (c, p) => kit.highlight(c, 'Find the number', 'number', 640, 300, p),
  tick: (c, p) => kit.tick(c, 640, 360, 80, { p }),
  cross: (c, p) => kit.cross(c, 640, 360, 80, { p }),
  warning: (c) => kit.warning(c, 640, 360, 80),
  arrow: (c, p) => kit.arrow(c, [[200, 200], [600, 400]], { p }),
  drawOn: (c, p) => kit.drawOn(c, [[200, 200], [400, 300], [600, 200]], p),
  ring: (c, p) => kit.ring(c, 640, 360, 80, p),
  badge: (c) => kit.badge(c, 'mid', 640, 360),
  callout: (c, p) => kit.callout(c, 'here', [500, 400], [700, 250], { p }),
  icons: (c) => kit.ICON_NAMES.forEach((n, i) => kit.icon(c, n, 200 + i * 110, 360, 64)),
  codeWindow: (c, p) => kit.codeWindow(c, B, ['const a = 1;', 'return a;'], { p, mark: 1 }),
  terminal: (c, p) => kit.terminal(c, { x: 200, y: 200, w: 880, h: 200 }, 'npm test', { p, output: ['ok 1', 'ok 2'], q: p }),
  statusList: (c, p) => kit.statusList(c, B, [{ label: 'a', state: 'pass' }, { label: 'b', state: 'fail' }, { label: 'c', state: 'run' }, { label: 'd', state: 'wait' }], { shown: p * 4, t: p }),
  cells: (c, p) => kit.cells(c, B, [1, 2, 3, 4, 5], { pointers: [{ label: 'low', at: p * 4 }, { label: 'mid', at: 2, side: 'above' }], showIndex: true, state: (i) => (i === 2 ? 'hit' : 'normal') }),
  diagram: (c, p) => kit.diagram(c, [{ id: 'a', label: 'A', x: 300, y: 300 }, { id: 'b', label: 'B', x: 900, y: 300 }, { id: 'c', label: 'C', x: 600, y: 520 }], [['a', 'b'], ['b', 'c']], { path: ['a', 'b', 'c'], p, appear: 3 * p, focus: 'b' }),
  barChart: (c, p) => kit.barChart(c, B, [{ label: 'x', value: kit.example(3) }, { label: 'y', value: kit.computed(7, 'test') }], { p, mark: 1, unit: ' ms' }),
  lineChart: (c, p) => kit.lineChart(c, B, [3, 5, 2, 8].map(kit.example), { p, labels: ['a', 'b', 'c', 'd'] }),
  progressBar: (c, p) => kit.progressBar(c, { x: 300, y: 400, w: 680, h: 24 }, p, { label: 'Loading' }),
  titleCard: (c, p) => kit.titleCard(c, 'Title', 'Subtitle here', { p }),
  lowerThird: (c, p) => kit.lowerThird(c, 'Name', 'role', { p }),
  stamp: (c, p) => kit.stamp(c, 'DONE', 640, 360, { p }),
  background: (c, p) => kit.background(c, pal, { pattern: 'dots', t: p * 10 }),
  backgroundGrid: (c, p) => kit.background(c, kit.PALETTES.light, { pattern: 'grid', t: p * 10 }),
};
const PS = [0, 0.01, 0.37, 0.5, 0.99, 1];

test('every kit part is deterministic, finite and independent of what was drawn before', () => {
  for (const [name, draw] of Object.entries(PARTS)) {
    for (const p of PS) {
      const a = logCtx(); draw(a.ctx, p);
      const b = logCtx(); PARTS.stamp(b.ctx, 0.5); PARTS.cells(b.ctx, 0.3); b.log.length = 0; draw(b.ctx, p);
      assert.deepEqual(b.log, a.log, `${name} at p=${p} drew differently after other parts`);
    }
  }
});

test('every part leaves the context as it found it (balanced save/restore, opacity unchanged)', () => {
  for (const [name, draw] of Object.entries(PARTS)) {
    const a = logCtx();
    a.ctx.globalAlpha = 0.5;
    draw(a.ctx, 0.5);
    assert.equal(a.ctx.globalAlpha, 0.5, `${name} changed globalAlpha`);
    assert.equal(a.log.filter((l) => l.startsWith('save(')).length, a.log.filter((l) => l.startsWith('restore(')).length, `${name}: save/restore unbalanced`);
  }
});

test('layout helpers return boxes inside what they were given, without overlaps', () => {
  const inside = (b, w) => b.x >= w.x - 1e-9 && b.y >= w.y - 1e-9 && b.x + b.w <= w.x + w.w + 1e-9 && b.y + b.h <= w.y + w.h + 1e-9;
  for (const n of [1, 2, 3, 5, 8]) {
    for (const boxes of [kit.row(n), kit.stack(n), kit.grid(n, 2), kit.row(n, kit.SAFE, { w: 100, h: 80 })]) {
      boxes.forEach((b) => assert.ok(inside(b, kit.SAFE), `box ${JSON.stringify(b)} leaves the safe area`));
      for (let i = 0; i < boxes.length; i++) for (let j = i + 1; j < boxes.length; j++) assert.ok(!kit.overlaps(boxes[i], boxes[j]), 'boxes overlap');
    }
  }
  const c = kit.centre(400, 200);
  assert.equal(kit.cx(c), 640); assert.equal(kit.cy(c), 360);
  assert.ok(inside(kit.SAFE, kit.FRAME));
});

test('time helpers: easings start at 0 and end at 1, progress clamps, readSeconds follows the reading rule', () => {
  for (const [n, f] of Object.entries(kit.ease)) { assert.ok(Math.abs(f(0)) < 1e-9, `${n}(0)`); assert.ok(Math.abs(f(1) - 1) < 1e-9, `${n}(1)`); }
  assert.equal(kit.progress(-5, 0, 1), 0); assert.equal(kit.progress(5, 0, 1), 1);
  assert.equal(kit.readSeconds('one two'), 1);
  assert.equal(kit.readSeconds('one two three four five six seven'), 2);
  const r1 = kit.rng(5), r2 = kit.rng(5);
  for (let i = 0; i < 10; i++) assert.equal(r1(), r2());
});

test('the theme has three complete palettes, at most four sizes plus mono, valid fonts', () => {
  const roles = Object.keys(kit.PALETTES.dark);
  for (const [n, p] of Object.entries(kit.PALETTES)) assert.deepEqual(Object.keys(p), roles, `palette ${n} roles`);
  assert.equal(Object.values(kit.TYPE).filter((r) => !r.mono).length, 4);
  for (const r of Object.keys(kit.TYPE)) assert.match(kit.font(r), /^\d00 \d+px .+/);
  assert.equal(kit.alpha('#4aa8ff', 0.3), 'rgba(74, 168, 255, 0.3)');
});

test('timeline: scenes follow each other on whole frames, transitions exist, render draws', () => {
  const f = kit.timeline([
    { name: 'A', dur: 2.01, draw: (c) => kit.background(c) },
    { name: 'B', dur: 3.337, draw: (c) => kit.background(c), enter: { kind: 'crossfade', dur: 0.5 } },
  ]);
  assert.equal(f.scenes[1].start, f.scenes[0].end);
  assert.ok(Math.abs(f.duration * 30 - Math.round(f.duration * 30)) < 1e-9);
  for (const kind of kit.TRANSITION_NAMES) {
    const g = kit.timeline([{ name: 'A', dur: 2, draw: (c) => kit.text(c, 'A', 640, 360) }, { name: 'B', dur: 2, draw: (c) => kit.text(c, 'B', 640, 360), enter: { kind, dur: 1 } }]);
    for (const t of [1.9, 2, 2.3, 2.5, 2.9, 3.5]) { const a = logCtx(); g.render(a.ctx, t); assert.ok(a.log.length > 0, `${kind} at ${t}`); }
  }
  assert.throws(() => kit.timeline([{ name: 'A', dur: 1, draw() {} }, { name: 'B', dur: 1, draw() {}, enter: { kind: 'spin', dur: 1 } }]), /does not exist/);
  assert.throws(() => kit.icon(logCtx().ctx, 'rocket', 0, 0, 10), /does not exist/);
});

// ---------------------------------------------------------------------------------------------------------------
// One head per arrow, and cards centred on the frame.
// ---------------------------------------------------------------------------------------------------------------

// Arrow heads in a log: beginPath, moveTo(tip), lineTo, lineTo, closePath. Returns their tips.
function headTips(log) {
  const tips = [];
  for (let i = 4; i < log.length; i++) {
    if (log[i] === 'closePath()' && log[i - 1].startsWith('lineTo(') && log[i - 2].startsWith('lineTo(') && log[i - 3].startsWith('moveTo(') && log[i - 4] === 'beginPath()') {
      tips.push(log[i - 3].slice(7, -1).split(',').map(Number));
    }
  }
  return tips;
}
const doubled = (tips) => tips.some((a, i) => tips.some((b, j) => j > i && Math.hypot(a[0] - b[0], a[1] - b[1]) < 4));

test('an arrow has one head at any moment, in every direction', () => {
  const C = [640, 360];
  const dirs = { right: [980, 360], left: [300, 360], up: [640, 150], down: [640, 570], diagonal: [950, 560], 'up-left': [330, 170] };
  for (const [name, end] of Object.entries(dirs)) {
    for (const p of [0.01, 0.5, 1]) {
      const a = logCtx(); kit.arrow(a.ctx, [C, end], { p });
      assert.equal(headTips(a.log).length, 1, `arrow ${name} at p=${p}: ${headTips(a.log).length} heads`);
    }
  }
  const nodes = [{ id: 'c', label: 'C', x: 640, y: 360 }, ...Object.entries(dirs).map(([id, [x, y]]) => ({ id, label: id, x, y }))];
  const routes = [...Object.keys(dirs).map((d) => ['c', d]), ...Object.keys(dirs).map((d) => [d, 'c']), ['c', 'right', 'c'], ['left', 'c', 'down', 'c']];
  for (const forward of [true, false]) {
    const edges = Object.keys(dirs).map((d) => (forward ? ['c', d] : [d, 'c']));
    for (const path of routes) {
      for (const p of [0, 0.01, 0.25, 0.5, 0.75, 0.99, 1]) {
        const a = logCtx(); kit.diagram(a.ctx, nodes, edges, { path, p, w: 120, h: 60 });
        assert.ok(!doubled(headTips(a.log)), `diagram route ${path.join('>')} (edges ${forward ? 'out' : 'in'}) at p=${p} draws two heads on one arrow end`);
      }
    }
  }
});

// A context that keeps the drawn bounds (in canvas pixels) of everything visible, leaving out the background:
// shapes as wide or as tall as the frame (fills, grids, dot fields, vignettes).
function boundsCtx() {
  let m = [1, 0, 0, 1, 0, 0];
  const st = { globalAlpha: 1, font: '10px sans-serif', textAlign: 'start', textBaseline: 'alphabetic', fillStyle: '#000', strokeStyle: '#000', lineWidth: 1, globalCompositeOperation: 'source-over' };
  const stack = [];
  let path = [];
  let b = null;
  const mul = (a, c) => [a[0] * c[0] + a[2] * c[1], a[1] * c[0] + a[3] * c[1], a[0] * c[2] + a[2] * c[3], a[1] * c[2] + a[3] * c[3], a[0] * c[4] + a[2] * c[5] + a[4], a[1] * c[4] + a[3] * c[5] + a[5]];
  const pt = (x, y) => [m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]];
  const add = (pts) => {
    if (st.globalAlpha < 0.05 || !pts.length) return;
    const xs = pts.map((q) => q[0]), ys = pts.map((q) => q[1]);
    const r = { x0: Math.min(...xs), y0: Math.min(...ys), x1: Math.max(...xs), y1: Math.max(...ys) };
    if (r.x1 - r.x0 > 0.9 * 1280 || r.y1 - r.y0 > 0.9 * 720) return;
    b = b ? { x0: Math.min(b.x0, r.x0), y0: Math.min(b.y0, r.y0), x1: Math.max(b.x1, r.x1), y1: Math.max(b.y1, r.y1) } : r;
  };
  const size = () => Number((/(\d+(?:\.\d+)?)px/.exec(st.font) || [0, 10])[1]);
  const textBox = (s, x, y) => {
    const z = size(), w = String(s).length * z * 0.55;
    const left = st.textAlign === 'center' ? x - w / 2 : st.textAlign === 'right' || st.textAlign === 'end' ? x - w : x;
    const top = y - z * ({ top: 0, hanging: 0.1, middle: 0.5, alphabetic: 0.8, ideographic: 0.9, bottom: 1 }[st.textBaseline] ?? 0.8);
    add([pt(left, top), pt(left + w, top), pt(left, top + z), pt(left + w, top + z)]);
  };
  const fns = {
    save() { stack.push({ ...st, m }); }, restore() { const s = stack.pop(); if (s) { m = s.m; delete s.m; Object.assign(st, s); } },
    translate(x, y) { m = mul(m, [1, 0, 0, 1, x, y]); }, scale(x, y) { m = mul(m, [x, 0, 0, y, 0, 0]); },
    rotate(a) { m = mul(m, [Math.cos(a), Math.sin(a), -Math.sin(a), Math.cos(a), 0, 0]); },
    setTransform(a, bb, c, d, e, f) { m = [a, bb, c, d, e, f]; }, getTransform() { return { a: m[0], b: m[1], c: m[2], d: m[3], e: m[4], f: m[5] }; },
    beginPath() { path = []; }, moveTo(x, y) { path.push(pt(x, y)); }, lineTo(x, y) { path.push(pt(x, y)); },
    arc(x, y, r) { path.push(pt(x - r, y - r), pt(x + r, y + r), pt(x - r, y + r), pt(x + r, y - r)); },
    arcTo(x1, y1, x2, y2) { path.push(pt(x1, y1), pt(x2, y2)); }, ellipse(x, y, rx, ry) { path.push(pt(x - rx, y - ry), pt(x + rx, y + ry)); },
    rect(x, y, w, h) { path.push(pt(x, y), pt(x + w, y + h), pt(x + w, y), pt(x, y + h)); }, roundRect(x, y, w, h) { fns.rect(x, y, w, h); },
    quadraticCurveTo(a, c, x, y) { path.push(pt(a, c), pt(x, y)); }, bezierCurveTo(a, c, d, e, x, y) { path.push(pt(a, c), pt(d, e), pt(x, y)); },
    fill() { add(path); }, stroke() { add(path); },
    fillRect(x, y, w, h) { add([pt(x, y), pt(x + w, y + h), pt(x + w, y), pt(x, y + h)]); }, strokeRect(x, y, w, h) { fns.fillRect(x, y, w, h); },
    fillText(s, x, y) { textBox(s, x, y); }, strokeText(s, x, y) { textBox(s, x, y); },
    measureText(s) { return { width: String(s).length * size() * 0.55 }; },
    createLinearGradient() { return { addColorStop() {} }; }, createRadialGradient() { return { addColorStop() {} }; },
  };
  const ctx = new Proxy({}, {
    get(_, p) { if (p === 'canvas') return { width: 1280, height: 720 }; if (p in st) return st[p]; return fns[p] ?? (() => {}); },
    set(_, p, v) { st[p] = v; return true; },
  });
  return { ctx, bounds: () => b };
}
const middleShare = (b) => ((b.y0 + b.y1) / 2) / 720;

test('the title card is centred a little above the middle (block middle at 46 to 50 % of the height)', () => {
  for (const [sub, kicker] of [[undefined, undefined], ['A subtitle', undefined], ['A subtitle', 'Kicker'], [undefined, 'Kicker']]) {
    const r = boundsCtx(); kit.titleCard(r.ctx, 'A title', sub, { kicker });
    const s = middleShare(r.bounds());
    assert.ok(s >= 0.46 && s <= 0.5, `titleCard (subtitle ${!!sub}, kicker ${!!kicker}): block middle at ${(s * 100).toFixed(1)} %`);
  }
  const ys = kit.column([64, 30, 80], { gap: 36 });
  assert.ok(Math.abs((ys[0] - 32 + ys[2] + 40) / 2 - kit.CARD_MIDDLE) < 1e-9);
});

// The cards of each recipe (the scenes that are a held block of lines), checked on their last frame.
const CARDS = { 'title.mjs': ['Name', 'End'], 'explainer.mjs': ['Question', 'Recap'], 'diagram.mjs': ['Title', 'Summary'], 'data.mjs': ['Question', 'Total', 'Trend'] };
test('every recipe card is centred a little above the middle (block middle at 46 to 50 % of the height)', async () => {
  const here = dirname(fileURLToPath(import.meta.url));
  const starter = join(here, '..', '..', '..', '..', 'skills', 'code-to-video', 'starter');
  const tmp = mkdtempSync(join(tmpdir(), 'c2v-cards-'));
  try {
    for (const [file, names] of Object.entries(CARDS)) {
      const dir = join(tmp, file.replace('.mjs', ''), 'film');
      cpSync(join(starter, 'film', 'kit'), join(dir, 'kit'), { recursive: true });
      cpSync(join(starter, 'recipes', file), join(dir, 'film.mjs'));
      const film = await import(pathToFileURL(join(dir, 'film.mjs')).href);
      for (const name of names) {
        const sc = film.scenes.find((s) => s.name === name);
        assert.ok(sc, `${file} has no scene "${name}"`);
        const r = boundsCtx(); film.renderFrame(r.ctx, Math.round(sc.end * 30 - 1) / 30);
        const s = middleShare(r.bounds());
        assert.ok(s >= 0.46 && s <= 0.5, `${file} scene "${name}": block y ${r.bounds().y0.toFixed(0)}-${r.bounds().y1.toFixed(0)}, middle at ${(s * 100).toFixed(1)} % of the height`);
      }
    }
  } finally { rmSync(tmp, { recursive: true, force: true }); }
});
// ---------------------------------------------------------------------------------------------------------------
// Steps, figures and readable colours.
// ---------------------------------------------------------------------------------------------------------------
test('trace records one state per note; stepTrack gives every state its own slot, long enough, in order', () => {
  const { states, result } = kit.trace((note) => { for (let i = 0; i < 3; i++) note({ i, sq: i * i }); return 'done'; });
  assert.equal(states.length, 3); assert.equal(result, 'done'); assert.ok(Object.isFrozen(states[0]));
  assert.throws(() => kit.trace(() => 1), /never called note/);
  const L = kit.cellsLayout({ x: 64, y: 260, w: 1152, h: 150 }, 10, { showIndex: true });
  const track = kit.stepTrack(states, { scene: 'S', heading: (s) => `State ${s.i} squared is ${s.sq}`, caption: (s) => `A longer caption about state ${s.i} that takes time to read`, marks: (s) => [{ label: 'p', at: s.i * 2 }], x: L.x, hold: 1 });
  assert.equal(track.count, 3);
  track.slots.forEach((sl, i) => {
    assert.ok(sl.dur >= 1.6 + 0.55 - 1e-9, `slot ${i} lasts ${sl.dur} s`);
    if (i) assert.ok(Math.abs(sl.start - track.slots[i - 1].end) < 1e-9, 'slots follow each other');
    assert.equal(track.at(sl.start + 0.01).i, i);
  });
  assert.ok(track.duration >= track.slots[2].end - 1e-9);
  // Pointers slide from the previous state's place to this one's, and arrive.
  const s1 = track.slots[1].start;
  assert.equal(track.pointers(s1)[0].at, 0);
  assert.equal(track.pointers(s1 + 1)[0].at, 2);
  assert.ok(track.pointers(s1 + 0.3)[0].at > 0 && track.pointers(s1 + 0.3)[0].at < 2);
  // The manifest the test reads: every state's texts, and where its pointers are.
  const m = track.manifest;
  assert.equal(m.scene, 'S'); assert.equal(m.count, 3);
  assert.deepEqual(m.states[1].texts, ['Step 2 of 3', 'State 1 squared is 1', 'A longer caption about state 1 that takes time to read']);
  assert.deepEqual(m.states[2].anchors, [{ text: 'p', x: L.x(4) }]);
  assert.throws(() => kit.stepTrack([{ a: 1 }, { a: 1 }], { heading: () => 'Same' }), /same heading/);
  assert.throws(() => kit.stepTrack([], { heading: () => 'x' }), /non-empty/);
});

test('cellsLayout is where cells() draws: pointer labels sit at x(at) and pointerY(side)', () => {
  const B2 = { x: 64, y: 260, w: 1152, h: 150 };
  const L = kit.cellsLayout(B2, 6, { showIndex: true });
  const a = logCtx();
  const boxes = kit.cells(a.ctx, B2, [1, 2, 3, 4, 5, 6], { showIndex: true, pointers: [{ label: 'lo', at: 2 }, { label: 'mid', at: 3.5, side: 'above' }] });
  assert.deepEqual(boxes, L.boxes);
  const at = (label) => a.log.find((l) => l.startsWith(`fillText(${label},`));
  assert.equal(at('lo'), `fillText(lo,${Math.round(L.x(2) * 1000) / 1000},${Math.round((L.pointerY('below') + 1) * 1000) / 1000})`);
  assert.equal(at('mid'), `fillText(mid,${Math.round(L.x(3.5) * 1000) / 1000},${Math.round((L.pointerY('above') + 1) * 1000) / 1000})`);
});

test('figures: charts and counts take only figures; an example is said on screen', () => {
  assert.equal(kit.valueOf(kit.given(3, 'the owner'), 'x'), 3);
  assert.throws(() => kit.valueOf(3, 'barChart value 1'), /barChart value 1 is the bare number 3/);
  assert.throws(() => kit.given(3), /needs a second argument/);
  assert.throws(() => kit.example(NaN), /finite number/);
  assert.ok(kit.isExample(kit.computed(5, 'sum', [kit.example(2), kit.given(3, 'x')])));
  assert.ok(!kit.isExample(kit.computed(5, 'sum', [kit.given(2, 'x')])));
  const drawn = (fn) => { const a = logCtx(); fn(a.ctx); return a.log.filter((l) => l.startsWith('fillText(')).join(' '); };
  assert.match(drawn((c) => kit.barChart(c, B, [{ label: 'a', value: kit.example(3) }])), /Example figures/);
  assert.doesNotMatch(drawn((c) => kit.barChart(c, B, [{ label: 'a', value: kit.given(3, 'x') }])), /Example/);
  assert.match(drawn((c) => kit.lineChart(c, B, [1, 2].map(kit.example))), /Example figures/);
  assert.match(drawn((c) => kit.countUp(c, 0, kit.example(42), 1, 640, 300, { suffix: ' ms' })), /42 ms \(example\)/);
  assert.throws(() => kit.barChart(logCtx().ctx, B, [{ label: 'a', value: 3 }]), /barChart value 1 \("a"\) is the bare number 3/);
  assert.throws(() => kit.countUp(logCtx().ctx, 0, 42, 1, 0, 0), /countUp is the bare number 42/);
});

test('the kit chooses readable text colours: every role on bg and surface, and the parts that put text on a fill', () => {
  for (const [name, pal] of Object.entries(kit.PALETTES)) {
    for (const ground of [pal.bg, pal.surface]) {
      for (const role of ['text', 'muted']) assert.ok(kit.contrast(pal[role], ground) >= 4.5, `${name}: ${role} on ${ground}: ${kit.contrast(pal[role], ground).toFixed(2)}`);
      for (const role of ['accent', 'accent2', 'good', 'bad']) assert.ok(kit.contrast(pal[role], ground) >= 3, `${name}: ${role} on ${ground}: ${kit.contrast(pal[role], ground).toFixed(2)}`);
    }
    // A hit cell's number, on its tinted fill.
    const fill = kit.flat(kit.alpha(pal.accent, 0.25), pal.surface);
    assert.ok(kit.contrast(kit.readable(pal.accent, fill, { pal }), fill) >= 4.5, `${name}: hit cell`);
    // readable() keeps a colour that reads and replaces one that does not.
    assert.equal(kit.readable(pal.text, pal.surface, { pal }), pal.text);
    assert.notEqual(kit.readable(pal.surface, pal.surface, { pal }), pal.surface);
  }
  assert.equal(kit.flat('rgba(255, 255, 255, 0.5)', '#000000'), '#808080');
  assert.ok(Math.abs(kit.contrast('#ffffff', '#000000') - 21) < 1e-9);
});

test('headingLines: one block, the stated gaps, centred where asked, lines readable apart', () => {
  const L = kit.headingLinesLayout(3);
  assert.equal(Math.round((L.top + L.bottom) / 2), kit.CARD_MIDDLE);
  assert.equal(L.lines[0] - 15 - (L.heading + 22), 26);
  assert.equal(L.lines[1] - L.lines[0], 48);
  const U = kit.headingLinesLayout(2, { within: { x: 0, y: 300, w: 1280, h: 300 } });
  assert.equal((U.top + U.bottom) / 2, 450);
  const a = logCtx();
  kit.headingLines(a.ctx, 'Recap', ['one', 'two'], { numbered: true });
  assert.ok(a.log.some((l) => l.startsWith('fillText(1. one,')) && a.log.some((l) => l.startsWith('fillText(2. two,')));
});

// ---------------------------------------------------------------------------------------------------------------
// The 3D layer (film/kit/3d.mjs): data checked when made, poses pure and right, the stand-in picture drawable.
const box3 = () => [
  k3.part('base', k3.shape.box(1, 0.1, 0.5), { material: 'wood', at: [0, 0.05, 0] }),
  k3.group('lid', [k3.part('lid panel', k3.shape.panel(1, 0.5, 0.02), { material: 'wood-dark', turn: [-90, 0, 0] })], { at: [0, 0.11, 0] }),
  k3.part('knob', k3.shape.sphere(0.03), { material: 'metal', at: [0.3, 0.15, 0] }),
];
const stageOf = (extra = {}) => k3.stage3d({ parts: box3(), pal, ...extra });

test('3D shapes know their bounds; parts and materials refuse bad values', () => {
  assert.deepEqual(k3.shape.box(1, 2, 3).min, [-0.5, -1, -1.5]);
  assert.deepEqual(k3.shape.cylinder(0.1, 1, { axis: 'x' }).size, [1, 0.2, 0.2]);
  assert.deepEqual(k3.shape.extrude([[0, 0], [1, 0], [0, 2]], 0.1).max, [1, 2, 0.05]);
  assert.ok(k3.shape.panel(1, 1).radius <= 0.003);
  assert.throws(() => k3.shape.box(0, 1, 1), /width is 0/);
  assert.throws(() => k3.part('x', k3.shape.box(1, 1, 1), { material: 'gold' }), /material "gold" does not exist/);
  assert.throws(() => k3.part('x', k3.shape.box(1, 1, 1), { color: 'red' }), /palette role/);
  assert.equal(k3.materialOf('paint', undefined, pal).color, pal.accent);
  assert.equal(k3.materialOf('wood', 'accent2', pal).color, pal.accent2);
  assert.notEqual(k3.materialOf('matte', undefined, kit.PALETTES.light).color, k3.materialOf('matte', undefined, kit.PALETTES.dark).color);
  assert.throws(() => k3.stage3d({ parts: [...box3(), k3.part('base', k3.shape.box(1, 1, 1))] }), /two parts or groups are called "base"/);
  assert.throws(() => stageOf({ moves: [k3.slide('nothing', 0, 1)] }), /names "nothing", which is not a part/);
  assert.throws(() => stageOf({ moves: [k3.slide('knob', 0, 1), k3.drop('knob', 2, 1)] }), /enters twice/);
  assert.throws(() => stageOf({ moves: [k3.orbit(0, 4, 90), k3.orbit(2, 4, 0)] }), /both change yaw at the same time/);
});

test('3D moves: a drop never goes below its place, entrances hide the part before, hinges and explodes return', () => {
  assert.equal(k3.dropHeight(0), 1);
  assert.equal(k3.dropHeight(1), 0);
  for (let p = 0; p <= 1; p += 0.01) assert.ok(k3.dropHeight(p) >= 0 && k3.dropHeight(p) <= 1);
  const S = stageOf({ moves: [
    k3.drop('knob', 1, 1), k3.hinge('lid', 3, 1, { axis: 'x', pivot: [0, 0, -0.25], to: -80 }), k3.hinge('lid', 5, 1, { axis: 'x', pivot: [0, 0, -0.25], to: 0 }),
    k3.explode(['base', 'knob'], 7, { dur: 0.5, hold: 0.5, distance: 0.2 }),
  ] });
  const knob = (t) => S.pose(t).parts.find((q) => q.name === 'knob');
  assert.equal(knob(0.5).opacity, 0);
  assert.ok(knob(1.5).corners[0].y > knob(2.5).corners[0].y);
  const rest = S.restCorners('knob');
  knob(2.5).corners.forEach((c, i) => assert.ok(c.distanceTo(rest[i]) < 1e-9));
  const lidY = (t) => Math.max(...S.pose(t).parts.find((q) => q.name === 'lid panel').corners.map((c) => c.y));
  assert.ok(lidY(4.5) > lidY(2.5) + 0.3, 'the lid is open between its hinge moves');
  assert.ok(Math.abs(lidY(6.5) - lidY(2.5)) < 1e-9, 'and shut again after');
  assert.ok(knob(7.75).corners[0].distanceTo(rest[0]) > 0.05, 'exploded');
  assert.ok(knob(8.6).corners[0].distanceTo(rest[0]) < 1e-9, 'and back');
  assert.equal(S.finalHinge('lid panel'), 0);
});

test('3D poses are pure functions of t; camera fit frames what it is asked to; moves are smooth', () => {
  const S = stageOf({ camera: { yaw: 30, pitch: 20, fit: 0.6 }, moves: [k3.orbit(0, 4, 120), k3.dolly(4, 2, { fit: 0.8, on: ['knob'] }), k3.cut(7, { yaw: 0, fit: 0.5 })] });
  const key = (t) => JSON.stringify(S.pose(t).parts.map((q) => q.world.elements.concat(q.opacity)).concat(S.pose(t).camera.eye.toArray()));
  const a = key(2.5); S.pose(6.1); S.pose(0); assert.equal(key(2.5), a);
  const extent = (P, names) => Math.max(...P.parts.filter((q) => !names || names.includes(q.name)).flatMap((q) => q.corners).map((c) => { const p = c.clone().applyMatrix4(P.camera.viewProj); return Math.max(Math.abs(p.x), Math.abs(p.y)); }));
  assert.ok(Math.abs(extent(S.pose(0)) - 0.6) < 0.01, `fit 0.6 at the start gives ${extent(S.pose(0))}`);
  assert.ok(Math.abs(extent(S.pose(6.5), ['knob']) - 0.8) < 0.02, `fit 0.8 on the knob gives ${extent(S.pose(6.5), ['knob'])}`);
  assert.equal(S.pose(6.9).camera.cut, 0);
  assert.equal(S.pose(7).camera.cut, 1);
  for (let f = 1; f < 120; f++) assert.ok(S.pose(f / 30).camera.eye.distanceTo(S.pose((f - 1) / 30).camera.eye) < 0.06 * S.pose(f / 30).camera.dist);
});

test('3D labels sit beside the subject, inside the safe area, apart from each other', () => {
  const labels = ['One', 'Two', 'Three', 'Four'].map((s, i) => k3.label(s, { part: i % 2 ? 'knob' : 'base', at: 'top', from: 1, to: 4 }));
  const S = stageOf({ labels });
  const P = S.pose(2);
  const L = S.labelsAt(P);
  const sb = S.subjectBox(P);
  for (const x of L) {
    assert.ok(x.alpha > 0.99);
    assert.ok(x.box.x0 >= 64 && x.box.x1 <= 1216 && x.box.y0 >= 64 && x.box.y1 <= 656, `${x.text} inside SAFE`);
    assert.ok(x.box.x1 <= sb.x0 || x.box.x0 >= sb.x1, `${x.text} beside the subject`);
  }
  for (let i = 0; i < L.length; i++) for (let j = i + 1; j < L.length; j++) {
    const a = L[i].box, b = L[j].box;
    assert.ok(!(a.x0 < b.x1 && b.x0 < a.x1 && a.y0 < b.y1 && b.y0 < a.y1), `${L[i].text} and ${L[j].text} apart`);
  }
});

test('3D stand-in picture: finite, deterministic, at least five drawing calls, labels drawn with the 2D kit', () => {
  const S = stageOf({ moves: [k3.slide('knob', 0.5, 1)], labels: [k3.label('Knob', { part: 'knob', from: 1, to: 3 })] });
  const film = k3.film3d(S, [{ name: 'A', dur: 2 }, { name: 'B', dur: 2, overlay: (c) => k3.subtitle(c, 'A caption here') }]);
  assert.equal(film.duration, 4);
  assert.equal(S.duration, 4);
  for (const t of [0, 0.7, 2.5, 3.9]) {
    const a = logCtx(), b = logCtx();
    film.render(a.ctx, t); film.render(logCtx().ctx, 3.3 - t); film.render(b.ctx, t);
    assert.deepEqual(a.log, b.log, `t=${t}`);
    assert.ok(a.log.filter((l) => /^(fill|stroke|fillRect|fillText)\(/.test(l)).length >= 5, `t=${t}: enough drawing`);
    if (t === 2.5) assert.ok(a.log.some((l) => l.startsWith('fillText(Knob')) && a.log.some((l) => l.startsWith('fillText(A caption here')));
  }
});
