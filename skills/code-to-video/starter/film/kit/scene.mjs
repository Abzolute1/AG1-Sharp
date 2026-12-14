// Scenes, transitions and backgrounds. A scene is a function draw(ctx, t, dur) of its own local time t (0 at the
// scene's start); it draws the whole frame, background first, and holds its last state when t runs past dur.
import { ease, clamp, rng } from './time.mjs';
import { W, H, palette, isLight, alpha } from './theme.mjs';
import { fade, place } from './draw.mjs';

// A quiet background: the palette's bg, a faint grid or dots (seeded), a vignette. t makes it drift slowly.
export function background(ctx, pal = palette(), { pattern = 'grid', vignette = true, t = 0, seed = 7 } = {}) {
  ctx.fillStyle = pal.bg;
  ctx.fillRect(0, 0, W, H);
  const drift = (t * 6) % 64;
  if (pattern === 'grid') {
    ctx.save();
    ctx.strokeStyle = alpha(pal.text, 0.06); ctx.lineWidth = 1;
    ctx.beginPath();
    for (let x = -64 + drift; x <= W; x += 64) { ctx.moveTo(x, 0); ctx.lineTo(x, H); }
    for (let y = 40; y <= H; y += 64) { ctx.moveTo(0, y); ctx.lineTo(W, y); }
    ctx.stroke();
    ctx.restore();
  } else if (pattern === 'dots') {
    const r = rng(seed);
    ctx.fillStyle = alpha(pal.text, 0.13);
    ctx.beginPath();
    for (let i = 0; i < 90; i++) {
      const x = (r() * (W + 64) + drift) % (W + 64) - 32;
      const y = r() * H;
      const s = 1 + r() * 1.5;
      ctx.moveTo(x + s, y); ctx.arc(x, y, s, 0, Math.PI * 2);
    }
    ctx.fill();
  }
  if (vignette) {
    const g = ctx.createRadialGradient(W / 2, H / 2, H * 0.35, W / 2, H / 2, H * 0.95);
    g.addColorStop(0, 'rgba(0, 0, 0, 0)');
    g.addColorStop(1, isLight(pal) ? 'rgba(0, 0, 0, 0.05)' : 'rgba(0, 0, 0, 0.45)');
    ctx.fillStyle = g;
    ctx.fillRect(0, 0, W, H);
  }
}

// Transitions: from scene drawing a() to scene drawing b() as p goes 0 -> 1 (p already eased).
export const transitions = {
  // A true cross-fade: b laid over a at opacity p. Both stay bright the whole time.
  crossfade(ctx, a, b, p) { a(); fade(ctx, p, b); },
  // Through the background colour: a fades to it, then b fades up from it. Use for a change of subject.
  dip(ctx, a, b, p, pal = palette()) {
    if (p < 0.5) a(); else b();
    const k = p < 0.5 ? p * 2 : (1 - p) * 2;
    ctx.save(); ctx.fillStyle = alpha(pal.bg, clamp(k)); ctx.fillRect(0, 0, W, H); ctx.restore();
  },
  // b is revealed left to right behind a moving edge.
  wipe(ctx, a, b, p, pal = palette()) {
    a();
    const x = W * p;
    ctx.save(); ctx.beginPath(); ctx.rect(0, 0, x, H); ctx.clip(); b(); ctx.restore();
    if (p > 0 && p < 1) { ctx.fillStyle = pal.accent; ctx.fillRect(x - 2, 0, 4, H); }
  },
  // a slides out to the left while b slides in from the right.
  push(ctx, a, b, p) {
    place(ctx, { dx: -W * p }, a);
    place(ctx, { dx: W * (1 - p) }, b);
  },
  // a grows slightly and fades as b settles from slightly large: a gentle move forward.
  scale(ctx, a, b, p) {
    place(ctx, { s: 1 + 0.08 * p }, a);
    fade(ctx, p, () => place(ctx, { s: 1 + 0.08 * (1 - p) }, b));
  },
};
export const TRANSITION_NAMES = Object.keys(transitions);

// Builds a film from scenes: timeline([{ name, dur, draw, enter: { kind: 'crossfade', dur: 0.6 } }, ...]).
// `enter` is the transition from the previous scene, played over the first `enter.dur` seconds of this one.
// Returns { duration, scenes, render(ctx, t) }: export scenes as `scenes`, call render in renderFrame.
export function timeline(list) {
  let s = 0;
  const items = list.map((it) => {
    if (it.enter && !transitions[it.enter.kind]) throw new Error(`transition "${it.enter.kind}" does not exist; use one of ${TRANSITION_NAMES.join(', ')}`);
    const dur = Math.max(1 / 30, Math.round(it.dur * 30) / 30);   // whole frames, so the film's length is too
    const o = { ...it, dur, start: s, end: s + dur };
    s += dur;
    return o;
  });
  // Scene bounds and the duration are exact multiples of a frame (no rounding drift between them).
  const frames = (x) => Math.round(x * 30) / 30;
  items.forEach((it) => { it.start = frames(it.start); it.end = frames(it.end); });
  const duration = items.length ? items[items.length - 1].end : 0;
  return {
    duration,
    scenes: items.map(({ name, start, end }) => ({ name, start, end })),
    render(ctx, t) {
      let i = items.findIndex((it) => t >= it.start && t < it.end);
      if (i < 0) i = items.length - 1;
      const it = items[i];
      const lt = t - it.start;
      const enter = it.enter;
      if (i > 0 && enter && lt < enter.dur) {
        const prev = items[i - 1];
        const p = ease.inOut(lt / enter.dur);
        transitions[enter.kind](ctx, () => prev.draw(ctx, t - prev.start, prev.dur), () => it.draw(ctx, lt, it.dur), p, enter.palette);
      } else {
        it.draw(ctx, lt, it.dur);
      }
    },
  };
}
