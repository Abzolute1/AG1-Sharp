// RECIPE: a small data story (about 22 s): where the minutes of a commute go.
// Copy to film/film.mjs, then change DATA, WEEK and the words. Shape: the question -> the parts as growing bars ->
// the total counting up -> one trend line -> a held conclusion. Every number on screen is computed from the data,
// so the captions stay literally true when the data changes. The data here is made up, so it is example(): the kit
// writes "Example figures" on the charts. Numbers the owner gives are given(n, 'where from'); sums are computed().
import {
  timeline, background, usePalette, W, SAFE, progress, ease, readSeconds,
  titleCard, column, icon, fade, barChart, lineChart, countUp, text, highlight, fadeRise, box, example, computed, valueOf,
} from './kit/index.mjs';

const pal = usePalette('dark');   // 'dark', 'light' or 'contrast': every kit part follows it
const DATA = [
  { label: 'Walk', value: example(6) },
  { label: 'Wait', value: example(9) },
  { label: 'Train', value: example(22) },
  { label: 'Walk', value: example(5) },
];
const WEEK = { labels: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'], values: [7, 12, 9, 15, 4].map(example) };   // minutes waited

// valueOf() reads a figure's number, and stops the film with a clear message if a value has no origin.
const MINUTES = DATA.map((d) => valueOf(d.value, `DATA value "${d.label}"`));
const TOTAL = computed(MINUTES.reduce((s, v) => s + v, 0), 'the sum of the parts', DATA.map((d) => d.value));
const BIG_AT = MINUTES.indexOf(Math.max(...MINUTES));
const BIG = DATA[BIG_AT];
const SHARE = Math.round((100 * MINUTES[BIG_AT]) / TOTAL.value);
const WAITS = WEEK.values.map((f) => valueOf(f, 'WEEK value'));
const WORST = WEEK.labels[WAITS.indexOf(Math.max(...WAITS))];
const CAPTION = `${BIG.label} is ${SHARE}% of the trip`;
const TREND = `Waiting was longest on ${WORST}`;
const CHART = box(SAFE.x + 96, 180, SAFE.w - 192, 400);

function question(ctx, t) {
  background(ctx, pal, { pattern: 'grid', t });
  // The kicker label is on screen from the first frame; the card's block is centred by the kit.
  titleCard(ctx, 'Where do the minutes go?', 'One commute, four parts', { kicker: 'By the numbers', p: progress(t, 0.2, 1.6, ease.linear), pal });
}

function parts(ctx, t) {
  background(ctx, pal, { pattern: 'grid', t: t + 4 });
  text(ctx, 'Minutes per part', W / 2, SAFE.y + 44, { role: 'heading', color: pal.text, alpha: progress(t, 0.1, 0.5) });
  const mark = t > 3 ? BIG_AT : -1;
  barChart(ctx, CHART, DATA, { p: progress(t, 0.5, 2.2, ease.linear), unit: ' min', mark, pal });
  highlight(ctx, CAPTION, `${SHARE}%`, W / 2, 612, progress(t, 3.4, 0.6), { role: 'body', color: pal.text, alpha: progress(t, 3.0, 0.4), mark: pal.accent });
}

function total(ctx, t) {
  background(ctx, pal, { pattern: 'grid', t: t + 12 });
  // Nothing new appears until the transition (0.7 s) is over, so the chart and the count never overlap.
  // The card's block (icon, words, count, note) centred a little above the middle of the frame.
  const [yIcon, yWords, yCount, yNote] = column([64, 44, 64, 30], { gap: 26 });
  fade(ctx, progress(t, 0.3, 0.4), () => icon(ctx, 'clock', W / 2, yIcon, 64, { color: pal.accent, width: 4 }));
  fadeRise(ctx, 'Door to door', W / 2, yWords, progress(t, 0.7, 0.5), { role: 'heading', color: pal.muted });
  countUp(ctx, 0, TOTAL, progress(t, 0.9, 1.6, ease.out), W / 2, yCount, { role: 'title', color: pal.text, suffix: ' minutes', alpha: progress(t, 0.8, 0.3) });
  text(ctx, `${DATA.length} parts added up`, W / 2, yNote, { role: 'body', color: pal.muted, alpha: progress(t, 2.0, 0.5) });
}

function trend(ctx, t) {
  background(ctx, pal, { pattern: 'grid', t: t + 16 });
  text(ctx, 'Minutes waited, this week', W / 2, SAFE.y + 44, { role: 'heading', color: pal.text, alpha: progress(t, 0.1, 0.5) });
  lineChart(ctx, CHART, WEEK.values, { p: progress(t, 0.5, 2.0), labels: WEEK.labels, pal });
  text(ctx, TREND, W / 2, 612, { role: 'body', color: pal.text, alpha: progress(t, 2.6, 0.5) });
}

const film = timeline([
  { name: 'Question', dur: 3.5, draw: question },
  { name: 'Parts', dur: 3.6 + readSeconds(CAPTION) + 0.6, draw: parts, enter: { kind: 'crossfade', dur: 0.7 } },
  { name: 'Total', dur: 4.5, draw: total, enter: { kind: 'scale', dur: 0.7 } },
  { name: 'Trend', dur: 2.8 + readSeconds(TREND) + 2, draw: trend, enter: { kind: 'crossfade', dur: 0.7 } },
]);

export const meta = { title: 'Where do the minutes go?', width: 1280, height: 720, fps: 30, duration: film.duration };
export const scenes = film.scenes;
export function renderFrame(ctx, t) { film.render(ctx, t); }
