// Time: easings, progress, stagger, reading time. Every function is pure.

export const clamp = (x, lo = 0, hi = 1) => (x < lo ? lo : x > hi ? hi : x);
export const lerp = (a, b, p) => a + (b - a) * p;
// Maps x from [a, b] to [0, 1], clamped.
export const unlerp = (a, b, x) => (b === a ? (x >= b ? 1 : 0) : clamp((x - a) / (b - a)));

export const ease = {
  linear: (p) => clamp(p),
  inOut: (p) => { p = clamp(p); return p < 0.5 ? 4 * p * p * p : 1 - Math.pow(-2 * p + 2, 3) / 2; },
  out: (p) => 1 - Math.pow(1 - clamp(p), 3),
  in: (p) => Math.pow(clamp(p), 3),
  outExpo: (p) => { p = clamp(p); return p === 1 ? 1 : 1 - Math.pow(2, -10 * p); },
  // A little past the end and back; may exceed 1 (clamp before using it as an opacity).
  outBack: (p) => { p = clamp(p); const c = 1.70158; return 1 + (c + 1) * Math.pow(p - 1, 3) + c * Math.pow(p - 1, 2); },
};

// 0 before second `start`, 1 after `start + dur`, eased in between.
export function progress(t, start, dur, easing = ease.inOut) {
  return easing(dur <= 0 ? (t >= start ? 1 : 0) : clamp((t - start) / dur));
}

// Up at `start` over `fadeIn`, held, down over `fadeOut` ending at `end`. 0..1.
export function span(t, start, end, fadeIn = 0.4, fadeOut = 0.4) {
  return Math.min(progress(t, start, fadeIn), 1 - progress(t, end - fadeOut, fadeOut));
}

// Start time of item i in a group that enters one after another.
export const stagger = (start, i, gap = 0.12) => start + i * gap;

// The shortest time (seconds) a text may stay fully readable: at least 1 s, and 1 s per 3.5 words.
// The film tests apply the same rule (test 8). Ask this instead of guessing.
export function readSeconds(text) {
  const words = String(text).trim().split(/\s+/).filter(Boolean).length;
  return Math.max(1, words / 3.5);
}

// A seeded random generator: rng(42)() gives the same numbers every time. Make it at module level or per call.
export function rng(seed) {
  return () => {
    seed |= 0; seed = (seed + 0x6D2B79F5) | 0;
    let x = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    x = (x + Math.imul(x ^ (x >>> 7), 61 | x)) ^ x;
    return ((x ^ (x >>> 14)) >>> 0) / 4294967296;
  };
}
