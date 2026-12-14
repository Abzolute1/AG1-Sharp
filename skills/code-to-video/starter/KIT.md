# The kit (film/kit/)

`import { ... } from './kit/index.mjs';` in film/film.mjs. `index.mjs` exports every name in this file. Sizes,
positions and colours of every part are written here, so you never need to read the kit's source.
Everything is pure: same arguments, same picture. `b` is a box `{x, y, w, h}`; `p` is progress 0..1; a text's `y`
is the middle of its line. Pick the palette once, at the top of film.mjs: `const pal = usePalette('dark');`
(`'dark'`, `'light'` or `'contrast'`); every part then uses it unless given `pal` or `color`.
Opacity: wrap drawing in `fade(ctx, a, fn)`; never set `ctx.globalAlpha` yourself (transitions rely on it).

## Film structure
- `timeline([{ name, dur, draw(ctx, t, dur), enter: { kind, dur } }])` -> `{ duration, scenes, render(ctx, t) }`. Each `draw` gets its own local `t` and draws its whole frame, background first. `enter` plays a transition from the previous scene over this scene's first `enter.dur` s. Scene lengths are rounded to whole frames.
- Transitions (`kind`): `crossfade` (true cross-fade), `wipe`, `push`, `scale`, `dip` (through the background; only for a change of subject).
- `background(ctx, pal, { pattern: 'grid' (default) | 'dots' | 'none', vignette: true, t })` quiet moving texture over the whole frame.

## Steps (every film that shows a process: an algorithm, a protocol, a pipeline)
The film computes what it shows: its code runs the real thing on the film's data and gets a list of states.
- `trace(run)` -> `{ states, result }`. `run(note)` is the real process; it calls `note({ ... })` once per step with what the viewer must see (for binary search: `lo, hi, mid, value, verdict`). Record every pointer in every state from the first one (j at the last index before it moves), or it appears out of nowhere when it first gets a place.
- `stepTrack(states, { scene, heading, caption, label, marks, x, start = 0.6, hold = 2.6, move = 0.6 })` -> `track`. `heading(state, i)` must differ for every state (put the state's values in it); `caption(state, i)` says what happens or why; `label(state, i, n)` is the badge above (default `Step 2 of 3`; `false` for none); `marks(state, i)` -> `[{ label, at, side, color }]` pointers for `cells`; `x(at)` their x (`cellsLayout(...).x`). Each state's slot lasts max(`hold`, max(1.6, readSeconds(heading), readSeconds(label)) + 0.55, `move` + 0.65 + readSeconds(caption)) seconds, rounded up to whole frames; `track.duration` = `start` + the sum of the slots. Shorter words make shorter slots.
- `track.count`, `track.duration` (make the scene at least this long; 1 s more holds the last state), `track.slots[i]` `{ start, end }`, `track.at(t)` -> `{ i, state, prev, u, k, last }` (`u` time into the slot, `k` 0..1 as pointers move), `track.pointers(t)` (pass as `cells(..., { pointers })`), `track.draw(ctx, t, { labelY: 84, headingY: 148, captionY: 600 })` draws the state's badge, heading (44 px) and caption (30 px), `track.headings`, `track.captions`.
- `export const steps = track.manifest;` The test (11) then checks that every state is on screen 1.5 s or more, in order, with no other state's text, with its pointers where the state puts them, and that any "N checks" (steps, moves, comparisons, ...) has N = `track.count`. Write counts as `${track.count}`.
- `recipes/explainer.mjs` does all of this for binary search.

## Figures (numbers shown as facts)
- `given(n, 'what the owner said')`, `computed(n, 'how', [figures it came from])`, `example(n)`. Computed from any example, it is an example.
- `barChart` values, `lineChart` values and `countUp`'s `to` must be figures: a bare number stops the film with a message naming it. An example is said on screen: charts write "Example figures" at their top right, `countUp` adds "(example)".
- `valueOf(f, where)` the number inside (throws for a bare number), `isExample(f)`, `isFigure(f)`.

## Time
- `progress(t, start, dur, easing = ease.inOut)` 0 before `start`, 1 after `start + dur`.
- `span(t, start, end, fadeIn = .4, fadeOut = .4)` opacity of something shown from `start` to `end`.
- `stagger(start, i, gap = .12)` start time of the i-th item of a group.
- `readSeconds(text)` = max(1, words / 3.5): seconds a text must stay still and fully visible (test 8's rule).
- `ease.linear|inOut|out|in|outExpo|outBack`, `clamp(x, lo=0, hi=1)`, `lerp(a, b, p)`, `unlerp(a, b, x)`, `rng(seed)` seeded random.

## Theme
- `W` 1280, `H` 720, `FRAME`, `SAFE` `{x 64, y 64, w 1152, h 592}` (keep everything in it), `SPACE {xs 8, s 16, m 24, l 40, xl 64}`.
- `usePalette(name)` sets and returns the film's palette; `palette()` returns it; `PALETTES.dark|light|contrast`; `isLight(pal)`.

| role | dark | light | contrast | use |
| --- | --- | --- | --- | --- |
| bg | #0e1116 | #f6f4ef | #000000 | the ground |
| surface | #1b2029 | #ffffff | #111111 | panels, cells, boxes |
| line | #3a4250 | #cfcac0 | #9a9a9a | outlines, axes, grey arrows (not text) |
| text | #e8ebf0 | #1d1f24 | #ffffff | words |
| muted | #8b94a3 | #6b6f78 | #c8c8c8 | secondary words |
| accent | #f5a524 | #d9480f | #ffd400 | the one thing to look at |
| accent2 | #4aa8ff | #1c6dd0 | #00e5ff | pointers, labels |
| good / bad | #3ccf8e / #f0555a | #2b8a3e / #c92a2a | #00e676 / #ff5252 | pass / fail |

- Every role reads on `bg` and `surface` (text and muted 4.5:1, the others 3:1). `contrast(a, b)` the ratio; `flat(top, base)` the solid colour of a see-through colour over a base; `readable(want, fill)` returns `want` if it reads on `fill`, else text or bg. The kit's parts choose their text colours with it.
- Text roles (`role`): `title` 64 px / 700, `heading` 44 / 600, `body` 30 / 400, `label` 22 / 600, `mono` 24 / 400. `font(role, weight)`, `sizeOf(role)`, `alpha(hex, a)` -> `rgba(...)`.

## Layout (return boxes)
- `column(heights, { gap = 24, middle })` centre y of each item of a block centred on `CARD_MIDDLE` (346, 48 % of the height): use it for every card.
- `centre(w, h, within = SAFE)`, `row(n, within, { gap, w, h })`, `stack(n, within, { gap, w, h })`, `grid(cols, rows, within, { gap })`: boxes centred in `within`.
- `box(x, y, w, h)`, `cx(b)`, `cy(b)`, `inset(b, d)`, `top(b, h)`, `below(b, h, gap)`, `left(b, w)`, `rightOf(b, w, gap)`, `overlaps(a, b)`.

## Drawing
- `fade(ctx, a, fn)`, `place(ctx, { dx, dy, s, cx, cy, angle }, fn)` move/scale/turn what fn draws.
- `panel(ctx, b, { fill, stroke, width = 2, r = 12 })` rounded box, `polyline(ctx, pts, { color, width, dash })`, `partOf(pts, p)`.
- Draw panels and highlights first, then the text on them: a shape drawn over a text tints it (test 13).

## Text (opts: `role = 'body', weight, color = text, align = 'center', alpha`)
- `text(ctx, str, x, y, opts)`, `textBox(ctx, str, b, { role, align, valign })` wraps inside b, returns the box used.
- `typeOn(ctx, str, x, y, p, opts)` with cursor, `fadeRise(ctx, str, x, y, p, opts)` fades in rising 16 px into place.
- `countUp(ctx, from, toFigure, p, x, y, { role, color, decimals, prefix, suffix, alpha })`, `highlight(ctx, str, word, x, y, p, { mark })` a bar behind one word.
- `measure(ctx, str, role)` width in px, `wrap(ctx, str, maxW, role)` lines.

## Marks and icons (s = size in px)
- `tick(ctx, x, y, s, { p })`, `cross(ctx, x, y, s, { p })`, `warning(ctx, x, y, s)`.
- `arrow(ctx, [[x, y], ...], { color, width = 3, head, p, dash })` draws on with p; one head, ending exactly at the last point (head `max(20, width * 6)` px). `drawOn(ctx, pts, p)` a line.
- `ring(ctx, x, y, r, p, { color, track, width })`.
- `badge(ctx, str, x, y, { color, fill = surface, textColor, role = 'label' })` pill centred at (x, y), 37 px tall, text width + 26 px wide; returns its box.
- `callout(ctx, str, [tx, ty], [lx, ly], { p })` badge at (lx, ly) with a line to a dot at the target.
- `icon(ctx, name, x, y, s, { color, width })`; names: `file folder gear search lock user clock play` (`ICON_NAMES`).

## Components
- `headingLines(ctx, heading, lines, { within, middle, numbered, appear })` a heading (44 px) with lines (30 px) under it as one block: 26 px under the heading, 18 px between lines, each line centred (`numbered` aligns them left as a block centred under the heading). Centred on `CARD_MIDDLE`, or on the middle of the box `within` (the space under a row of cells). `appear` counts items shown, heading first. Use it for every recap and list of takeaways; `headingLinesLayout(n, opts)` gives the ys. Test 10 fails two texts one above the other closer than a fifth of the smaller one's size.
- `titleCard(ctx, title, subtitle, { p, kicker })` kicker badge, title (64 px), accent rule, subtitle (30 px muted); the block is centred on `CARD_MIDDLE` for you.
- `lowerThird(ctx, title, sub, { p })` caption bar 96 px tall at the lower left of `SAFE`.
- `codeWindow(ctx, b, lines, { p, title, mark })` editor; p types the code; mark highlights a line; lines 38 px apart from b.y + 68.
- `terminal(ctx, b, command, { p, output: [...], q })` command typed by p, output lines by q.
- `statusList(ctx, b, [{ label, state: 'pass'|'fail'|'run'|'wait' }], { shown, t, words })` rows stacked in b (12 px gaps), icon 36 px from the left, label (30 px) at +72, PASS / FAIL at the right (`words: false` hides them).
- `cells(ctx, b, values, { state: i => 'normal'|'dim'|'hit'|'focus', pointers: [{ label, at, side, color }], showIndex, cell = 140 })` a row of values with pointers (`at` may be fractional to slide). Returns the cell boxes.
- `cellsLayout(b, n, { cell, showIndex })` where `cells` draws: `boxes`, `x(at)` centre x of cell `at`, `top`, `bottom`, `pointerY(side)` y of a pointer's badge. Cells: `min(cell, fit)` wide with 16 px gaps, 0.8 x cell tall, centred in b; values 44 px bold; index 22 px, 26 px under the cell; a pointer's arrow ends 8 px from the cell (below: 44 px when indexes show) and its badge sits 52 px further out.
- `diagram(ctx, nodes [{ id, label, x, y }], edges [[from, to]], { appear, path: [ids], p, focus, w = 240, h = 88 })` boxes w x h centred on each node, arrows between them (one head each), the path drawn in the accent as p grows, `focus` marks one node. Labels 30 px when all fit, else 22 px.
- `barChart(ctx, b, [{ label, value: figure }], { p, unit, mark, max })` bars between b.y + 40 and b.y + b.h - 44, each value (22 px) 20 px above its bar, labels 26 px under the axis. `lineChart(ctx, b, figures, { p, labels, unit })` the line inside b (labels need 48 px at the bottom), values 28 px above the points.
- `progressBar(ctx, b, p, { label })` label and percentage 24 px above b. `stamp(ctx, str, x, y, { p, color })` lands like a rubber stamp, 80 px tall.

## 3D (film/kit/3d.mjs: `import { ... } from './kit/3d.mjs';`)
You describe parts, moves and a camera; the stage does all the 3D (projection, depth, lighting, shadows, materials)
with three.js inside the kit. Never write projection, sorting or shading yourself, and never import three.
Units: metres and degrees. Axes: x right, y up, z toward the viewer at yaw 0; the floor is y = 0. Times are seconds of
the whole film. Every function checks its arguments and throws a message naming the bad one.
- Shapes (`shape.`, centred on their middle): `box(w, h, d)` (2 mm rounded edges), `roundedBox(w, h, d, r = 0.012)`, `panel(w, h, t = 0.018)` a board, big faces facing z (turn it `[-90, 0, 0]` to lie flat, `[0, 90, 0]` to face x), `cylinder(r, h, { axis = 'y' })`, `sphere(r)`, `extrude([[x, y], ...], depth, { bevel = 0.003 })` an outline in x/y pushed `depth` along z.
- `part(name, shape, { material = 'matte', color, at = [0, 0, 0], turn = [0, 0, 0] })` `at` is where its middle rests, `turn` degrees about x, y, z. `group(name, [parts], { at, turn })` parts that move together (children's `at` is relative to the group). Names are unique; moves, labels and shots use them (a group's name means all its parts).
- Materials (`material`), each from the palette: `wood` (light oak, grain), `wood-dark` (walnut), `metal` (brushed steel), `metal-dark`, `plastic` (white, glossy), `glass` (clear, 30 % opaque), `matte` (soft grey, lighter in the light palette), `paint` (the palette's accent, lacquered). `color` overrides the colour: a palette role (`'accent2'`) or `'#rrggbb'`. `MATERIALS`, `MATERIAL_NAMES`, `materialOf(role, color, pal)`.
- Part moves (each ends with the part at its `at`; before its entrance a part is hidden):
  - `place(name, start, { dur = 0.6 })` fades in while it settles the last 3 cm onto its place. `slide(name, start, dur, { from = [0, 0, 0.5], ease = 'out' })` comes from an offset in metres, or `'above' | 'below' | 'left' | 'right' | 'front' | 'back'` (0.5 m). `drop(name, start, dur, { height = 0.6 })` falls, lands at 62 % of dur and settles with two small bounces (never under its place).
  - `assemble([names], start, { each = 0.8, gap = 0.25, from = 'above', distance = 0.5, how = 'slide' | 'drop', ease })` one after another: part i starts at start + i x (each + gap) (a negative gap overlaps them). The test checks every part is home when the last one lands.
  - `hinge(name, start, dur, { axis = 'y', pivot = [0, 0, 0], from, to = 90, ease = 'inOut' })` turns about an axis through `pivot` (in the part's own coordinates, from its middle) to `to` degrees (0 = its assembled place); `from` defaults to where the last hinge left it. Close a door with a second hinge `to: 0`.
  - `explode([names], start, { dur = 1.2, hold = 1.5, distance = 0.3, centre })` parts move apart from `centre` (default: their middle; the farthest moves `distance`, the others less, evenly), hold, come back: 2 x dur + hold s in all.
  - `motion(name, start, dur, p => ({ offset: [x, y, z], turn: [x, y, z] }))` your own move; p 0..1 eased; it holds fn(0) before and fn(1) after, so return zeros there unless it stays moved. Must be pure (test 3D 8).
- Camera (`stage3d`'s `camera: { yaw = 30, pitch = 18, fov = 30, fit = 0.62, target, dist, on }`) looks at `target` (default the middle of all parts) from `dist` m (default: as near as `fit` allows), turned `yaw` degrees about y and raised `pitch` degrees. `fit` = the share of the half-frame the parts named in `on` (default all) fill, so 0.62 leaves a margin; the kit works the distance out. Moves, one at a time per property:
  - `orbit(start, dur, yaw, { pitch, ease = 'inOut' })` to that yaw (and pitch). `dolly(start, dur, metres | { fit, on: [names], when })` nearer or farther; `when` = fit the parts as they are at that time (an exploded view). `lookAt(start, dur, [x, y, z] | name | 'centre')`. `cut(at, { yaw, pitch, dist, fit, on, target, fov })` jumps; the only allowed jump (test 3D 7).
- Labels: `label(text, { part, at = 'centre' | 'top' | 'front' | 'left' | 'right' | [x, y, z], from, to, side = 'auto' | 'left' | 'right', pin })` a kit badge (22 px) beside the subject, a line to a dot on the part; it fades in and out over 0.4 s and keeps its place while shown (`pin: [x, y]` forces a screen place). Keep each one `labelSeconds(text)` or more. The kit stacks the labels of a side apart.
- `stage3d({ parts, moves, camera, labels, shots: [{ from, to, show: [names] }], floor = 'studio' | 'grid' | 'none', pal, quality = 2 })` -> stage `S`. A shot declares a close-up: during it only `show` must be wholly in frame (test 3D 3). `S.pose(t)` (camera and every part at t), `S.project(P, [x, y, z])` -> `{ x, y, inFront }`, `S.partNames`, `S.centre`, `S.radius`. `floor` 'studio' is a soft pool of light that fades into the background.
- `film3d(S, [{ name, dur, overlay(ctx, t, dur) }])` -> `{ duration, scenes, at(name), render(ctx, t) }`. Draws per frame: the background, the 3D picture (soft shadows, key/fill/rim light, tone mapping, antialiasing), a vignette, the labels, then your `overlay` (local `t`) with the 2D kit. `at(name)` is a scene's start. Export `stage = S`, `scenes = film.scenes`, `renderFrame = film.render`.
- `subtitle(ctx, str, { alpha, pal })` a caption (body, 30 px) at y 638 on a soft scrim of the background: the one way to put words over the lower frame.
- In Node (`npm test`) and in a preview without WebGL the stage draws a flat stand-in from the same projection; in the preview the real 3D. `window.showFrame(N)` then answers `look3d`: blank, unlit, cut off, or no WebGL.

## Recipes (recipes/, each a complete film that passes `npm test`; copy one to film/film.mjs and change it)
`title.mjs` a title film; `explainer.mjs` a process computed with `trace` and `stepTrack` (binary search); `diagram.mjs` boxes, arrows and a route; `data.mjs` bars, a count and a line from figures. 3D: `assembly3d.mjs` a wardrobe assembled part by part (drops, slides, hinged doors, a close-up shot, labels, a slow orbit); `object3d.mjs` one object on a turntable that comes apart in an exploded view, each part named.
