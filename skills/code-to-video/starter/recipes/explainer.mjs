// RECIPE: a step-by-step explainer (about 25 s): binary search, computed, not drawn by hand.
// Copy to film/film.mjs, then change the data, the process and the words. Shape: the question -> the data ->
// one slot per state of the real process -> a recap held still.
// The film runs the real algorithm on its own data (binarySearch below) and records one state per step (trace).
// Every heading, caption, pointer and count on screen is a function of a state, so the film shows exactly what the
// algorithm did, and the film test checks it through the exported `steps`. For another process: write the real
// thing, call note({ ... }) once per step with what the viewer must see, and keep the rest of this file's shape.
import {
  timeline, background, usePalette, W, SAFE, progress, ease, readSeconds, stagger,
  titleCard, cells, cellsLayout, text, badge, fade, headingLines, trace, stepTrack,
} from './kit/index.mjs';

const pal = usePalette('dark');   // 'dark', 'light' or 'contrast': every kit part follows it
const VALUES = [2, 5, 8, 12, 16, 23, 38, 56, 72, 91];   // sorted: binary search needs it
const TARGET = 23;

// The real algorithm. note() records the state the viewer sees at each check: the range still searched, the middle,
// and what the comparison decided. lo and hi are the range BEFORE the comparison; the next state has the new range.
function binarySearch(values, target, note) {
  let lo = 0, hi = values.length - 1;
  while (lo <= hi) {
    const mid = Math.floor((lo + hi) / 2);
    const value = values[mid];
    const verdict = value === target ? 'found' : value < target ? 'right' : 'left';
    note({ lo, hi, mid, value, verdict });
    if (verdict === 'found') return mid;
    if (verdict === 'right') lo = mid + 1; else hi = mid - 1;
  }
  return -1;
}
const { states, result: FOUND_AT } = trace((note) => binarySearch(VALUES, TARGET, note));

const ROW = { x: SAFE.x, y: 260, w: SAFE.w, h: 150 };
const CELLS = cellsLayout(ROW, VALUES.length, { showIndex: true });
const SEARCH = 'Search';
const track = stepTrack(states, {
  scene: SEARCH,
  label: (s, i, n) => `Check ${i + 1} of ${n}`,
  heading: (s) => `Middle of ${s.lo} to ${s.hi}: index ${s.mid}`,
  caption: (s) => (s.verdict === 'found' ? `${s.value} = ${TARGET}: found at index ${s.mid}`
    : `${s.value} ${s.verdict === 'right' ? '<' : '>'} ${TARGET}, so keep the ${s.verdict} half`),
  // lo and hi below the cells, mid above, so two pointers on one cell never cover each other.
  marks: (s) => [
    { label: 'lo', at: s.lo, color: pal.accent2 },
    { label: 'hi', at: s.hi, color: pal.accent2 },
    { label: 'mid', at: s.mid, color: pal.accent, side: 'above' },
  ],
  x: CELLS.x,
});
export const steps = track.manifest;   // the film test checks the film against this list

function question(ctx, t) {
  background(ctx, pal, { t });
  // The kicker label is on screen from the first frame; the card's block is centred by the kit.
  titleCard(ctx, 'Binary search', `Find ${TARGET} in a sorted list`, { kicker: 'How it works', p: progress(t, 0.2, 1.6, ease.linear), pal });
}

const SETUP_CAPTION = `Where is ${TARGET}? Look in the middle first`;
function setup(ctx, t) {
  background(ctx, pal, { t: t + 4 });
  badge(ctx, 'Setup', W / 2, SAFE.y + 20, { color: pal.accent2 });
  text(ctx, `${VALUES.length} numbers, sorted`, W / 2, SAFE.y + 84, { role: 'heading', color: pal.text, alpha: progress(t, 0.1, 0.5) });
  // The cells come in one after another; nothing points at the target: the search has to find it.
  fade(ctx, progress(t, 0.3, 0.4), () => cells(ctx, ROW, VALUES, { showIndex: true, pal, state: (i) => (t > stagger(0.4, i, 0.08) ? 'normal' : 'dim') }));
  text(ctx, SETUP_CAPTION, W / 2, 600, { role: 'body', color: pal.text, alpha: progress(t, 1.3, 0.5) });
}

function search(ctx, t) {
  background(ctx, pal, { t: t + 9 });
  const { state: s, u } = track.at(t);
  const found = s.verdict === 'found' && u > 0.6;
  cells(ctx, ROW, VALUES, {
    showIndex: true, pal,
    state: (i) => (i < s.lo || i > s.hi ? 'dim' : i === s.mid ? (found ? 'hit' : 'focus') : 'normal'),
    pointers: track.pointers(t),
  });
  track.draw(ctx, t, { pal });   // label, heading and caption of the state on screen
}

// The count comes from the list: the test fails a "3 checks" that is not the number of states.
const RECAP_HEAD = `Found ${TARGET} at index ${FOUND_AT} in ${track.count} checks`;
const RECAP = ['Look at the middle number', `Keep the half that can still hold ${TARGET}`, `${VALUES.length} numbers took ${track.count} checks`];
function recap(ctx, t) {
  background(ctx, pal, { t: t + 22 });
  // Heading and lines as one block placed by the kit: never by hand (test 10 fails texts set against each other).
  // appear: the heading, then one line every 0.4 s. With a row of cells above, pass within: the space under it.
  headingLines(ctx, RECAP_HEAD, RECAP, { numbered: true, pal, appear: (t - 0.1) / 0.4 });
}

const film = timeline([
  { name: 'Question', dur: 3.5, draw: question },
  { name: 'Setup', dur: 1.8 + readSeconds(SETUP_CAPTION) + 0.6, draw: setup, enter: { kind: 'crossfade', dur: 0.7 } },
  { name: SEARCH, dur: track.duration + 1, draw: search, enter: { kind: 'crossfade', dur: 0.6 } },
  { name: 'Recap', dur: 1.7 + readSeconds(RECAP.join(' ')), draw: recap, enter: { kind: 'dip', dur: 0.8 } },
]);

export const meta = { title: 'Binary search', width: 1280, height: 720, fps: 30, duration: film.duration };
export const scenes = film.scenes;
export function renderFrame(ctx, t) { film.render(ctx, t); }
