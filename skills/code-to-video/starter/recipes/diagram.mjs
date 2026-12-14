// RECIPE: a diagram walk-through (about 22 s): how a chat message reaches a friend.
// Copy to film/film.mjs, then change NODES, EDGES, ROUTE and STEPS. Shape: title -> the parts appear -> the route is
// walked one hop at a time with a caption per hop -> a held summary. Captions stay still while they are read.
import {
  timeline, background, usePalette, W, H, SAFE, progress, ease, readSeconds,
  titleCard, diagram, text, fadeRise, icon, column, statusList, fade,
} from './kit/index.mjs';

const pal = usePalette('dark');   // 'dark', 'light' or 'contrast': every kit part follows it
// Node centres on 1280 x 720, kept inside the safe area and balanced around the middle.
const NODES = [
  { id: 'you', label: 'Your phone', x: 250, y: 330, icon: 'user' },
  { id: 'server', label: 'Chat server', x: 640, y: 330, icon: 'gear' },
  { id: 'store', label: 'Message store', x: 640, y: 520, icon: 'folder', iconLeft: true },
  { id: 'friend', label: "Friend's phone", x: 1030, y: 330, icon: 'user' },
];
const BOX_W = 260;   // wide enough for every label at body size
const EDGES = [['you', 'server'], ['server', 'store'], ['server', 'friend']];
const ROUTE = ['you', 'server', 'store', 'server', 'friend'];
// One caption per hop of ROUTE (ROUTE.length - 1 of them).
const STEPS = [
  'Your phone sends the message to the server',
  'The server saves a copy',
  'The saved copy is confirmed',
  'The server delivers it to your friend',
];
// Short labels for the summary list, one per step.
const DONE = ['Sent to the server', 'Saved', 'Confirmed', 'Delivered'];
const CAPTION = (i) => `${i + 1}. ${STEPS[i]}`;
// Start of hop i: each caption gets its reading time plus 1 s for its fade in and out.
const NOTE = 'Four hops, usually in well under a second';
const HOP = (i) => 0.6 + STEPS.slice(0, i).reduce((s, _, j) => s + 1 + readSeconds(CAPTION(j)), 0);

function titled(ctx, t) {
  background(ctx, pal, { t });
  // The kicker label is on screen from the first frame; the card's block is centred by the kit.
  titleCard(ctx, 'One message, four hops', 'What happens after you press send', { kicker: 'Behind the screen', p: progress(t, 0.2, 1.6, ease.linear), pal });
}

function iconsOver(ctx, appear) {
  // Above each box, or to its left where an arrow runs above it.
  NODES.forEach((n, i) => fade(ctx, Math.max(0, Math.min(1, appear - i)), () => icon(ctx, n.icon, n.iconLeft ? n.x - 170 : n.x, n.iconLeft ? n.y : n.y - 80, 40, { color: pal.muted, width: 3 })));
}

function parts(ctx, t) {
  background(ctx, pal, { t: t + 4 });
  text(ctx, 'The parts', W / 2, SAFE.y + 30, { role: 'heading', color: pal.text, alpha: progress(t, 0.1, 0.5) });
  const appear = progress(t, 0.5, 2.2, ease.linear) * NODES.length;
  diagram(ctx, NODES, EDGES, { w: BOX_W, appear, pal });
  iconsOver(ctx, appear);
}

function walk(ctx, t) {
  background(ctx, pal, { t: t + 8 });
  text(ctx, 'The route', W / 2, SAFE.y + 30, { role: 'heading', color: pal.text });
  // Hop i draws during [HOP(i), HOP(i) + 0.4]; p counts finished hops plus the fraction of the current one.
  let p = 0;
  for (let i = 0; i < STEPS.length; i++) p += progress(t, HOP(i), 0.4, ease.inOut);
  diagram(ctx, NODES, EDGES, { w: BOX_W, appear: NODES.length, path: ROUTE, p: p / STEPS.length, pal });
  iconsOver(ctx, NODES.length);
  // The caption of the hop being drawn or just drawn, still and centred under the diagram.
  const cur = Math.max(0, STEPS.findLastIndex((_, i) => t >= HOP(i)));
  const a = Math.min(progress(t, HOP(cur), 0.3), cur < STEPS.length - 1 ? 1 - progress(t, HOP(cur + 1) - 0.25, 0.25) : 1);
  text(ctx, CAPTION(cur), W / 2, H - SAFE.y - 30, { role: 'body', color: pal.text, alpha: a });
}

function summary(ctx, t) {
  background(ctx, pal, { t: t + 20 });
  // Heading, list and note as one block, centred a little above the middle of the frame.
  const [yHead, yList, yNote] = column([44, 260, 30], { gap: 32 });
  fadeRise(ctx, 'Delivered', W / 2, yHead, progress(t, 0.1, 0.5), { role: 'heading', color: pal.text });
  statusList(ctx, { x: 340, y: yList - 130, w: 600, h: 260 }, DONE.map((label) => ({ label, state: 'pass' })), { shown: progress(t, 0.4, 1.6, ease.linear) * STEPS.length, pal, words: false });
  text(ctx, NOTE, W / 2, yNote, { role: 'body', color: pal.muted, alpha: progress(t, 2.2, 0.6) });
}

const walkDur = HOP(STEPS.length - 1) + readSeconds(CAPTION(STEPS.length - 1)) + 1;
const film = timeline([
  { name: 'Title', dur: 3.5, draw: titled },
  { name: 'Parts', dur: 4, draw: parts, enter: { kind: 'crossfade', dur: 0.7 } },
  { name: 'Route', dur: walkDur, draw: walk, enter: { kind: 'crossfade', dur: 0.6 } },
  { name: 'Summary', dur: 3 + readSeconds(NOTE), draw: summary, enter: { kind: 'wipe', dur: 0.8 } },
]);

export const meta = { title: 'One message, four hops', width: 1280, height: 720, fps: 30, duration: film.duration };
export const scenes = film.scenes;
export function renderFrame(ctx, t) { film.render(ctx, t); }
