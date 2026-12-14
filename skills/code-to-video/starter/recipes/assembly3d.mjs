// RECIPE: a 3D assembly (about 31 s): a wardrobe built part by part under a slow orbiting camera, with callouts.
// Copy to film/film.mjs, then change the PARTS (sizes in metres), the ORDER they arrive in, the camera and the words.
// Shape: title over the empty studio -> the carcass goes up -> the inside -> the doors open and close -> held result.
// The stage does all the 3D (projection, depth, light, shadow): this file only says what, where and when.
import { usePalette, W, progress, span, ease, fadeRise } from './kit/index.mjs';
import { stage3d, film3d, shape, part, group, assemble, drop, slide, hinge, orbit, dolly, lookAt, label, subtitle } from './kit/3d.mjs';

const pal = usePalette('dark');   // 'dark', 'light' or 'contrast': the floor, the light and the labels follow it

// The wardrobe, in metres: X across, Y up, Z towards the camera. Boards are 18 mm thick.
const WIDE = 1.0, TALL = 1.8, DEEP = 0.55, T = 0.018, KICK = 0.08;
const INNER = WIDE - 2 * T;                 // between the sides
const SHELF_D = DEEP - 0.008;               // shelves stop short of the back board
const DOOR_W = WIDE / 2 - 0.002, DOOR_H = TALL - KICK + T - 0.004;
const DOOR_Z = DEEP / 2 + T / 2 + 0.002;    // just in front of the carcass
const flatBoard = [-90, 0, 0];              // a panel turned to lie flat (a shelf)
const sideBoard = [0, 90, 0];               // a panel turned to stand sideways (a side)

const handle = (name, x) => part(name, shape.roundedBox(0.016, 0.28, 0.024, 0.006), { material: 'metal', at: [x, 0.05, T / 2 + 0.012] });
const PARTS = [
  part('plinth', shape.box(INNER, KICK, T), { material: 'wood-dark', at: [0, KICK / 2, DEEP / 2 - 0.05] }),
  part('bottom', shape.panel(INNER, SHELF_D, T), { material: 'wood', at: [0, KICK + T / 2, 0.004], turn: flatBoard }),
  part('left side', shape.panel(DEEP, TALL, T), { material: 'wood', at: [-WIDE / 2 + T / 2, TALL / 2, 0], turn: sideBoard }),
  part('right side', shape.panel(DEEP, TALL, T), { material: 'wood', at: [WIDE / 2 - T / 2, TALL / 2, 0], turn: sideBoard }),
  part('back', shape.panel(INNER, TALL - KICK, 0.006), { material: 'matte', color: '#e8e3d9', at: [0, KICK + (TALL - KICK) / 2, -DEEP / 2 + 0.003] }),
  part('top', shape.panel(WIDE, DEEP, T), { material: 'wood', at: [0, TALL + T / 2, 0], turn: flatBoard }),
  part('shelf', shape.panel(INNER, SHELF_D, T), { material: 'wood', at: [0, 1.48, 0.004], turn: flatBoard }),
  part('rail', shape.cylinder(0.0125, INNER, { axis: 'x' }), { material: 'metal', at: [0, 1.36, 0.004] }),
  group('left door', [part('left panel', shape.panel(DOOR_W, DOOR_H, T), { material: 'wood' }), handle('left handle', DOOR_W / 2 - 0.05)],
    { at: [-WIDE / 4 - 0.001, KICK + DOOR_H / 2 + 0.002, DOOR_Z] }),
  group('right door', [part('right panel', shape.panel(DOOR_W, DOOR_H, T), { material: 'wood' }), handle('right handle', -DOOR_W / 2 + 0.05)],
    { at: [WIDE / 4 + 0.001, KICK + DOOR_H / 2 + 0.002, DOOR_Z] }),
];

// Scene lengths (seconds); every time below is counted from the film's start.
const LEN = { title: 3.5, carcass: 10.5, inside: 6, doors: 6.5, done: 4.5 };
const AT = { carcass: LEN.title, inside: LEN.title + LEN.carcass };
AT.doors = AT.inside + LEN.inside;
AT.done = AT.doors + LEN.doors;
const END = AT.done + LEN.done;
const OPEN = AT.doors + 2.4, CLOSE = AT.doors + 4.6;   // doors swing open, then shut

const S = stage3d({
  pal,
  parts: PARTS,
  // Where the camera starts: 38 degrees to the right of the front, 16 above, the whole wardrobe filling 60 %.
  camera: { yaw: 38, pitch: 16, fit: 0.6, fov: 30 },
  moves: [
    drop('plinth', 2.2, 1.1, { height: 0.5 }),
    assemble(['bottom', 'left side', 'right side', 'back', 'top'], AT.carcass + 0.3, { each: 1.1, gap: 0.45, from: 'above', distance: 0.7 }),
    slide('shelf', AT.inside + 0.2, 1.2, { from: [0, 0, 0.8] }),
    slide('rail', AT.inside + 1.6, 1.1, { from: [0, 0, 0.8] }),
    slide('left door', AT.doors - 0.6, 1.1, { from: [0, 0, 0.6] }),
    slide('right door', AT.doors - 0.2, 1.1, { from: [0, 0, 0.6] }),
    hinge('left door', OPEN, 1.4, { pivot: [-DOOR_W / 2, 0, -T / 2], to: -92 }),
    hinge('right door', OPEN + 0.15, 1.4, { pivot: [DOOR_W / 2, 0, -T / 2], to: 92 }),
    hinge('left door', CLOSE, 1.2, { pivot: [-DOOR_W / 2, 0, -T / 2], to: 0 }),
    hinge('right door', CLOSE + 0.15, 1.2, { pivot: [DOOR_W / 2, 0, -T / 2], to: 0 }),
    // The camera drifts round the front, rises and leans in to see the inside, and settles on a three-quarter view.
    orbit(AT.carcass, LEN.carcass, 14),
    dolly(AT.inside, 2, { fit: 0.58, on: ['shelf', 'rail'] }),
    lookAt(AT.inside, 2, 'rail'),
    orbit(AT.inside, LEN.inside, -6, { pitch: 9 }),
    dolly(AT.doors - 0.8, 2.2, { fit: 0.6 }),
    lookAt(AT.doors - 0.8, 2.2, 'centre'),
    orbit(AT.doors, LEN.doors + 1.5, -28, { pitch: 14 }),
  ],
  labels: [
    label('Sides', { part: 'left side', at: 'top', from: AT.carcass + 3.2, to: AT.carcass + 6.6 }),
    label('Back board', { part: 'back', at: [0.2, 0.3, 0], from: AT.carcass + 5.2, to: AT.carcass + 8.6 }),
    label('Hat shelf', { part: 'shelf', at: [-0.3, 0, 0], from: AT.inside + 1.2, to: AT.inside + 5.4 }),
    label('Hanging rail', { part: 'rail', at: [0.3, 0, 0], from: AT.inside + 2.6, to: AT.inside + 5.6 }),
    label('Doors on hinges', { part: 'right panel', at: 'right', from: OPEN + 0.6, to: CLOSE }),
  ],
  // What must be wholly in frame, and when (the 3D tests check it).
  shots: [
    { from: AT.inside, to: AT.doors + 1.4, show: ['shelf', 'rail'] },   // the close-up on the inside
    { from: AT.done, to: END, show: ['left door', 'right door', 'top', 'plinth'] },
  ],
});

// Words on screen. Captions say what the viewer cannot see: why, and what holds what. subtitle() shades the
// bottom of the frame under them, so they read over the picture.
const CAPTIONS = [
  { from: AT.carcass + 0.6, to: AT.carcass + 4.4, words: 'The carcass goes up first, from the floor upwards' },
  { from: AT.carcass + 5.2, to: AT.carcass + 9.6, words: 'The back board keeps the box square' },
  { from: AT.inside + 0.4, to: AT.inside + 5.6, words: 'Inside, a shelf for hats and a rail for hangers' },
  { from: AT.doors + 0.2, to: AT.doors + 6.2, words: 'The doors hang from the sides and swing open wide' },
];
function caption(ctx, t) {
  for (const c of CAPTIONS) {
    const a = span(t, c.from, c.to, 0.35, 0.35);
    subtitle(ctx, c.words, { alpha: a });
  }
}

const film = film3d(S, [
  { name: 'Title', dur: LEN.title, overlay: (ctx, t, dur) => {
    const out = 1 - progress(t, dur - 0.7, 0.6);
    fadeRise(ctx, 'A wardrobe, part by part', W / 2, 300, progress(t, 0.2, 0.9, ease.out), { role: 'title', color: pal.text, alpha: out });
    fadeRise(ctx, 'Built in real time, board by board', W / 2, 376, progress(t, 0.6, 0.9, ease.out), { role: 'body', color: pal.muted, alpha: out });
  } },
  { name: 'Carcass', dur: LEN.carcass, overlay: (ctx, t) => caption(ctx, t + AT.carcass) },
  { name: 'Inside', dur: LEN.inside, overlay: (ctx, t) => caption(ctx, t + AT.inside) },
  { name: 'Doors', dur: LEN.doors, overlay: (ctx, t) => caption(ctx, t + AT.doors) },
  { name: 'Done', dur: LEN.done, overlay: (ctx, t) => {
    subtitle(ctx, 'Ready for the first coat hanger', { alpha: progress(t, 0.4, 0.6) });
  } },
]);

export const meta = { title: 'A wardrobe, part by part', width: 1280, height: 720, fps: 30, duration: film.duration };
export const scenes = film.scenes;
export const stage = S;
export function renderFrame(ctx, t) { film.render(ctx, t); }
