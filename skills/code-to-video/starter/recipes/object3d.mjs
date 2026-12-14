// RECIPE: one object on a turntable, then an exploded view (about 23 s): a small speaker.
// Copy to film/film.mjs, then change the PARTS (sizes in metres), the words and the timings.
// Shape: title -> the parts stack up -> a slow turn with two callouts -> the parts lift apart and each is named ->
// they close up again -> held result. The camera circles the whole time; the stage does all the 3D.
import { usePalette, W, progress, span, ease, fadeRise } from './kit/index.mjs';
import { stage3d, film3d, shape, part, assemble, explode, orbit, dolly, lookAt, label, subtitle } from './kit/3d.mjs';

const pal = usePalette('dark');   // 'dark', 'light' or 'contrast'

// The speaker, stacked from the floor up (y is the middle of each part; heights in metres).
const STACK = [
  ['base', shape.cylinder(0.072, 0.014), { material: 'metal-dark' }],
  ['body', shape.cylinder(0.068, 0.15), { material: 'matte', color: '#c9ccd1' }],
  ['light ring', shape.cylinder(0.062, 0.012), { material: 'paint' }],
  ['top plate', shape.cylinder(0.068, 0.01), { material: 'metal' }],
  ['button', shape.cylinder(0.018, 0.006), { material: 'plastic' }],
];
let y = 0;
const PARTS = STACK.map(([name, s, opts]) => { const p = part(name, s, { ...opts, at: [0, y + s.size[1] / 2, 0] }); y += s.size[1]; return p; });
const NAMES = STACK.map(([name]) => name);
const HEIGHT = y;
// The camera looks a little below the middle, so the speaker sits a little high and the caption fits under it.
const AIM = [0, HEIGHT * 0.3, 0];

const LEN = { title: 3.5, turn: 6, apart: 7.5, together: 6 };
const AT = { turn: LEN.title, apart: LEN.title + LEN.turn };
AT.together = AT.apart + LEN.apart;
const END = AT.together + LEN.together;
const OPEN = AT.apart + 0.5, OPEN_DUR = 1.3, HOLD = 4.6;   // the exploded view: out, held, back
const SPREAD = 0.17;                                       // metres the top part rises
const BACK = OPEN + OPEN_DUR + HOLD;                       // when the parts start back

const S = stage3d({
  pal,
  parts: PARTS,
  camera: { yaw: 25, pitch: 20, fit: 0.56, fov: 28, target: AIM },
  moves: [
    assemble(NAMES, 2.9, { each: 0.55, gap: -0.2, from: 'above', distance: 0.12 }),
    // The exploded view spreads the stack upwards from the floor's middle point.
    explode(NAMES, OPEN, { dur: OPEN_DUR, hold: HOLD, distance: SPREAD, centre: [0, 0, 0] }),
    // One slow turn and a bit, all film long; ends 1.5 s early so the last frame holds still.
    orbit(0, END - 1.5, 25 + 320),
    dolly(OPEN - 0.3, 1.6, { fit: 0.66, when: OPEN + OPEN_DUR }),
    lookAt(OPEN - 0.3, 1.6, [0, (HEIGHT + SPREAD) / 2, 0]),
    dolly(BACK, 1.6, { fit: 0.56 }),
    lookAt(BACK, 1.6, AIM),
  ],
  labels: [
    label('Light ring', { part: 'light ring', at: 'centre', side: 'right', from: AT.turn + 0.8, to: AT.turn + 4.6 }),
    label('Soft-touch body', { part: 'body', at: 'centre', side: 'left', from: AT.turn + 1.4, to: AT.turn + 5.2 }),
    // Each part named while the view is held apart, alternating sides.
    ...NAMES.map((name, i) => label(name[0].toUpperCase() + name.slice(1), { part: name, at: 'centre', side: i % 2 ? 'left' : 'right',
      from: OPEN + OPEN_DUR + 0.2 + i * 0.25, to: BACK - 0.1 })),
  ],
  shots: [{ from: OPEN, to: BACK + 1.6, show: NAMES }],
});

const CAPTIONS = [
  { from: AT.turn + 0.4, to: AT.turn + 5.6, words: 'A small speaker, turned slowly under a soft key light' },
  { from: OPEN + OPEN_DUR, to: BACK, words: 'Lifted apart, every layer can be seen on its own' },
];

const film = film3d(S, [
  { name: 'Title', dur: LEN.title, overlay: (ctx, t, dur) => {
    const out = 1 - progress(t, dur - 0.9, 0.6);
    fadeRise(ctx, 'Studio speaker', W / 2, 300, progress(t, 0.2, 0.9, ease.out), { role: 'title', color: pal.text, alpha: out });
    fadeRise(ctx, 'A turntable look, then every part', W / 2, 376, progress(t, 0.6, 0.9, ease.out), { role: 'body', color: pal.muted, alpha: out });
  } },
  { name: 'Turntable', dur: LEN.turn, overlay: (ctx, t) => CAPTIONS.forEach((c) => subtitle(ctx, c.words, { alpha: span(t + AT.turn, c.from, c.to, 0.35, 0.35) })) },
  { name: 'Exploded', dur: LEN.apart, overlay: (ctx, t) => CAPTIONS.forEach((c) => subtitle(ctx, c.words, { alpha: span(t + AT.apart, c.from, c.to, 0.35, 0.35) })) },
  { name: 'Together', dur: LEN.together, overlay: (ctx, t) => {
    // The count is the stage's own: worked out by the film, not typed in.
    subtitle(ctx, `${S.partNames.length} parts, one quiet speaker`, { alpha: progress(t, 1.6, 0.6) });
  } },
]);

export const meta = { title: 'Studio speaker', width: 1280, height: 720, fps: 30, duration: film.duration };
export const scenes = film.scenes;
export const stage = S;
export function renderFrame(ctx, t) { film.render(ctx, t); }
