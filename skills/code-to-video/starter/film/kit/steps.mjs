// Steps: a film that shows a process (an algorithm, a protocol, a pipeline) computes what it shows. The film's code
// runs the real thing on the film's data and records one state per step (trace); stepTrack() turns that list into
// timed slots, and draws each slot's label, heading and caption and places its pointers from that slot's state.
// track.manifest, exported as `steps`, lets the film test check that every state is shown, in order, long enough,
// with its own texts and pointers, and that a count in the captions ("found in 3 checks") is the list's length.
import { clamp, lerp, ease, progress, readSeconds } from './time.mjs';
import { W, SAFE, palette } from './theme.mjs';
import { text } from './text.mjs';
import { badge } from './marks.mjs';
import { fade } from './draw.mjs';

// Runs run(note) once and returns { states, result }: every note(state) call records a copy of state.
//   const { states, result } = trace((note) => binarySearch(VALUES, 23, note));
export function trace(run) {
  const states = [];
  const result = run((state) => { states.push(Object.freeze({ ...state })); });
  if (!states.length) throw new Error('trace(run): run never called note(state); call note once per step of the process');
  return { states: Object.freeze(states), result };
}

const FADE_IN = 0.3;
const FADE_OUT = 0.25;
const MIN_ON = 1.6;   // seconds each state's heading is fully on screen at least (the test wants 1.5)

// stepTrack(states, { scene, heading, caption, label, marks, x, start, hold, move, countWords }) -> track
//   scene     the name of the scene that shows the steps (the test looks there)
//   heading   (state, i) => text naming this state; must differ between states (put the state's values in it)
//   caption   (state, i) => text saying what happens or why (optional)
//   label     (state, i, n) => small text above the heading; default `Step ${i + 1} of ${n}`; false for none
//   marks     (state, i) => [{ label, at, side, color }] pointers for cells() (at: an index); slide between states
//   x         (at) => the x of a pointer at index `at` (cellsLayout(...).x), so the test can check where they are
//   start     seconds into the scene when the first state appears (default 0.6)
//   hold      seconds per state at least (default 2.6; raised to fit the reading time of its texts)
//   move      seconds the pointers take to move to a new state (default 0.6); the caption comes after
// The track: { count, duration, states, slots: [{ start, end }], at(t), pointers(t), draw(ctx, t, opts), manifest }
// t is the scene's own time. duration is when the last state's slot has started and been read: make the scene
// at least that long (a little longer holds the last state still).
export function stepTrack(states, opts = {}) {
  const { scene, heading, caption, marks, x, start = 0.6, hold = 2.6, move = 0.6, countWords } = opts;
  const label = opts.label === undefined ? (s, i, n) => `Step ${i + 1} of ${n}` : opts.label;
  if (!Array.isArray(states) || !states.length) throw new Error('stepTrack(states): states must be a non-empty list (use trace())');
  if (typeof heading !== 'function') throw new Error('stepTrack(states, { heading }): heading must be a function (state, i) => text');
  const n = states.length;
  const H = states.map((s, i) => String(heading(s, i)));
  const C = states.map((s, i) => (caption ? String(caption(s, i)) : null));
  const L = states.map((s, i) => (label ? String(label(s, i, n)) : null));
  H.forEach((h, i) => { const j = H.indexOf(h); if (j !== i) throw new Error(`stepTrack(): states ${j + 1} and ${i + 1} have the same heading "${h}"; put the state's values in it so each step can be told apart`); });
  const slots = [];
  let s0 = start;
  H.forEach((h, i) => {
    const need = Math.max(hold,
      Math.max(MIN_ON, readSeconds(h), L[i] ? readSeconds(L[i]) : 0) + FADE_IN + FADE_OUT,
      C[i] ? move + FADE_IN + readSeconds(C[i]) + FADE_OUT + 0.1 : 0);
    const d = Math.ceil(need * 30) / 30;
    slots.push({ start: s0, end: s0 + d, dur: d });
    s0 += d;
  });
  const duration = s0;

  function at(t) {
    let i = 0;
    for (let j = 0; j < n; j++) if (t >= slots[j].start) i = j;
    const u = t - slots[i].start;
    const k = i === 0 || move <= 0 ? 1 : ease.inOut(clamp(u / move));
    return { i, state: states[i], prev: i > 0 ? states[i - 1] : null, u, k, n, last: i === n - 1 };
  }
  // Opacity of slot i's texts at local time u: in at the slot's start, out at its end (the last state stays).
  const shown = (i, u, from = 0) => Math.min(progress(u, from, FADE_IN, ease.linear), i === n - 1 ? 1 : 1 - progress(u, slots[i].dur - FADE_OUT, FADE_OUT, ease.linear));

  function pointers(t) {
    if (!marks) return [];
    const { i, state, prev, k } = at(t);
    const before = prev ? marks(prev, i - 1) : [];
    return marks(state, i).map((m) => {
      const was = before.find((b) => b.label === m.label);
      return { ...m, at: was ? lerp(was.at, m.at, k) : m.at };
    });
  }

  function draw(ctx, t, { x: cxText = W / 2, labelY = SAFE.y + 20, headingY = SAFE.y + 84, captionY = 600, pal = palette() } = {}) {
    if (t < start) return;
    const { i, u } = at(t);
    const a = shown(i, u);
    if (L[i]) fade(ctx, a, () => badge(ctx, L[i], cxText, labelY, { color: pal.accent2 }));
    text(ctx, H[i], cxText, headingY, { role: 'heading', color: pal.text, alpha: a });
    if (C[i]) text(ctx, C[i], cxText, captionY, { role: 'body', color: pal.text, alpha: shown(i, u, move) });
  }

  const manifest = Object.freeze({
    scene,
    count: n,
    // Frames from when a heading is on screen until the pointers have reached that state.
    settle: Math.max(0, Math.ceil((move - FADE_IN / 2) * 30)) + 2,
    countWords,
    states: states.map((s, i) => ({
      heading: H[i],
      texts: [L[i], H[i], C[i]].filter(Boolean),
      anchors: marks && x ? marks(s, i).map((m) => ({ text: String(m.label), x: x(m.at) })) : [],
    })),
  });

  return { count: n, duration, states, slots, headings: H, captions: C, at, pointers, draw, manifest };
}
