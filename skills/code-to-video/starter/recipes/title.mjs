// RECIPE: a title film (about 16 s). Copy to film/film.mjs, then change the words, the icons and the timings.
// Shape: an opening mark -> the name -> three ideas -> a held end card.
import {
  timeline, background, usePalette, W, H, SAFE, progress, stagger, ease, readSeconds,
  titleCard, ring, icon, badge, stamp, text, fadeRise, row, column, cx, cy, panel, fade,
} from './kit/index.mjs';

const pal = usePalette('dark');   // 'dark', 'light' or 'contrast': every kit part follows it
const NAME = 'Lighthouse';
const LINE = 'Small checks, every night.';
const IDEAS = [
  { icon: 'search', word: 'Look' },
  { icon: 'gear', word: 'Fix' },
  { icon: 'lock', word: 'Keep' },
];

// Scene 1: a ring draws itself around an icon; the frame is quiet and centred.
function opening(ctx, t) {
  background(ctx, pal, { pattern: 'dots', t });
  const p = progress(t, 0.3, 1.6, ease.inOut);
  ring(ctx, W / 2, H / 2, 90, p, { color: pal.accent, track: pal.surface, width: 8 });
  // Something is on screen from the first frame (it is the thumbnail): the icon, faint, then full.
  fade(ctx, 0.35 + 0.65 * progress(t, 1.2, 0.6), () => icon(ctx, 'play', W / 2, H / 2, 80, { color: pal.text, width: 4 }));
}

// Scene 2: the name and the line, centred, then still while it is read.
function name(ctx, t) {
  background(ctx, pal, { pattern: 'dots', t: t + 3 });
  // The kicker label is on screen from the first frame; the card's block is centred by the kit.
  titleCard(ctx, NAME, LINE, { kicker: 'Introducing', p: progress(t, 0.2, 1.8, ease.linear), pal });
}

// Scene 3: three ideas enter one after another, then a badge sums them up.
function ideas(ctx, t) {
  background(ctx, pal, { pattern: 'dots', t: t + 7 });
  text(ctx, 'Three habits', W / 2, SAFE.y + 40, { role: 'heading', color: pal.text, alpha: progress(t, 0.1, 0.5) });
  const cards = row(IDEAS.length, { x: SAFE.x, y: 210, w: SAFE.w, h: 260 }, { gap: 40, w: 280 });
  IDEAS.forEach((it, i) => {
    const p = progress(t, stagger(0.5, i, 0.35), 0.6, ease.out);
    const b = cards[i];
    fade(ctx, p, () => {
      const lift = (1 - p) * 24;
      panel(ctx, { ...b, y: b.y + lift }, { fill: pal.surface, stroke: pal.line, r: 18 });
      icon(ctx, it.icon, cx(b), cy(b) - 30 + lift, 72, { color: pal.accent, width: 4 });
      text(ctx, it.word, cx(b), b.y + b.h - 52 + lift, { role: 'heading', color: pal.text });
    });
  });
  fade(ctx, progress(t, 2.4, 0.5), () => badge(ctx, 'every night', W / 2, 560, { color: pal.accent2 }));
}

// Scene 4: the end card, held still to the last frame.
function end(ctx, t) {
  background(ctx, pal, { pattern: 'dots', t: t + 12 });
  const [yName, yLine, yStamp] = column([64, 30, 80], { gap: 36 });   // the block centred a little above the middle
  fadeRise(ctx, NAME, W / 2, yName, progress(t, 0.2, 0.8), { role: 'title', color: pal.text });
  fadeRise(ctx, LINE, W / 2, yLine, progress(t, 0.6, 0.8), { role: 'body', color: pal.muted });
  stamp(ctx, 'READY', W / 2, yStamp, { p: progress(t, 1.2, 0.5, ease.linear), color: pal.good });
}

const film = timeline([
  { name: 'Opening', dur: 3, draw: opening },
  { name: 'Name', dur: 4, draw: name, enter: { kind: 'crossfade', dur: 0.8 } },
  { name: 'Ideas', dur: 5, draw: ideas, enter: { kind: 'push', dur: 0.7 } },
  // The end card must hold long enough to read its words (readSeconds) after it has settled at 2 s.
  { name: 'End', dur: 2 + Math.max(2, readSeconds(`${NAME} ${LINE}`)), draw: end, enter: { kind: 'crossfade', dur: 0.8 } },
]);

export const meta = { title: NAME, width: 1280, height: 720, fps: 30, duration: film.duration };
export const scenes = film.scenes;
export function renderFrame(ctx, t) { film.render(ctx, t); }
