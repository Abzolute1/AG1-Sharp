# The film's contract

The film is code. Every frame is drawn by one JavaScript function on a Canvas 2D context. `npm test` checks every
rule below that a program can check; the few it cannot are marked as rules you keep yourself.

Given files, do not change them: `CONTRACT.md`, `KIT.md`, `index.html`, `player.mjs`, `package.json`,
`test/film.test.mjs`, `film/kit/` and `recipes/`. Install nothing. Use only what Node and the browser have built in.

## The format

- **1280 x 720**, **30 frames per second**, **10 to 60 seconds** (a whole number of frames).
- **3 to 8 scenes**, each at least 2 seconds, in order, the first starting at 0 and the last ending at the duration.
- No audio, no images, no web fonts, no files fetched, no network.

## The contract

The film is the ES module **`film/film.mjs`**. You may split it into more modules under `film/` and import them with
relative paths: your own modules (`import { steps } from './steps.mjs'`) and the kit in `film/kit/`
(`import { timeline, text } from './kit/index.mjs'`; see `KIT.md`). Nothing else may be imported: nothing outside
`film/`, no `node:` modules, no packages, no URLs. It must export exactly:

```js
export const meta = { title: 'Title of the film', width: 1280, height: 720, fps: 30, duration: 24 };

export const scenes = [
  { name: 'Opening', start: 0, end: 5 },    // seconds; names are unique
  // ... each scene starts where the previous one ends; the last ends at meta.duration
];

export function renderFrame(ctx, t) {
  // Draw the whole frame for time t (seconds, 0 <= t < duration) on ctx.
}
```

## Rules for `renderFrame(ctx, t)`

1. **It draws the whole frame**, starting with the background (fill all 1280 x 720). It is synchronous (not
   `async`) and returns nothing.
2. **It is a pure function of `t`.** The same `t` always gives exactly the same drawing, whatever was drawn before.
   No `Date`, no `performance.now()`, no `Math.random()` (not even while the module loads), no timers
   (`setTimeout`, `setInterval`, `requestAnimationFrame`), no `fetch`, and no state carried from one call to the next
   (no counters, no "previous position", no particles that update themselves). Compute every position from `t`.
   For variety use a seeded generator at module level:
   ```js
   function mulberry32(seed) {
     return () => { seed |= 0; seed = (seed + 0x6D2B79F5) | 0; let x = Math.imul(seed ^ (seed >>> 15), 1 | seed);
       x = (x + Math.imul(x ^ (x >>> 7), 61 | x)) ^ x; return ((x ^ (x >>> 14)) >>> 0) / 4294967296; };
   }
   const rand = mulberry32(42);                                   // module level: computed once
   const dots = Array.from({ length: 80 }, () => ({ x: rand() * 1280, y: rand() * 720 }));
   ```
3. **Only the Canvas 2D context you are given.** No `document`, `window`, `Image`, `Path2D`, `OffscreenCanvas`
   (the test runs in Node). Use `beginPath`, `moveTo`, `lineTo`, `arc`, `ellipse`, `rect`, `roundRect`,
   `bezierCurveTo`, `quadraticCurveTo`, `fill`, `stroke`, `fillRect`, `strokeRect`, `clip`, `fillText`,
   `strokeText`, `measureText`, `save`, `restore`, `translate`, `rotate`, `scale`, `setTransform`,
   `createLinearGradient`, `createRadialGradient`, `setLineDash` and the usual properties (`fillStyle`,
   `strokeStyle`, `globalAlpha`, `lineWidth`, `lineCap`, `font`, `textAlign`, `textBaseline`, `shadowBlur`,
   `shadowColor`). Not available: `drawImage`, `createPattern`, `getImageData`, `putImageData`.
4. **Every value is valid** (a browser ignores invalid values in silence and the frame just looks wrong):
   - every number is finite (watch divisions by zero, and `undefined` turning into `NaN`);
   - colours are `#rrggbb`, `#rrggbbaa`, `rgb()`, `rgba()`, `hsl()`, `hsla()` or a named colour, with real numbers;
   - `font` is a CSS shorthand: `"600 48px \"Segoe UI\", system-ui, sans-serif"` (optional weight, size in px,
     family);
   - `globalAlpha` within 0 to 1 (clamp after easings that overshoot); `lineWidth` above 0;
   - radii never negative (`Math.max(0, r)`); gradient stop offsets within 0 to 1;
   - every `save()` has its `restore()` in the same frame.
5. **Text:** never draw an empty string; skip text that lies wholly outside the canvas.
6. **Every frame draws a complete picture:** at least 5 drawing calls (`fill`, `stroke`, `fillRect`, `strokeRect`,
   `fillText`, `strokeText`).
7. **Every scene moves**, and its first and last frames differ from the neighbouring scene's.
8. **It is fast enough:** the test draws every frame into a recorder; the whole film must take less than about
   67 ms per frame there (60 s for a 30-second film). A few hundred drawing calls per frame is plenty.

## Text a viewer reads

A text counts as "on screen" while its opacity (`globalAlpha` times the colour's alpha) is 0.5 or more. The test
estimates each text's box from its font size, so keep some room around text. Text that is fully covered by a
rectangle filled after it (as in a cross-fade or a dip) has its opacity reduced by that rectangle's opacity, and text
wholly outside the current `clip()` region (as in a wipe) is not on screen.

9. **Safe area:** text that stays on screen for half a second or more stays at least **48 px** from every edge.
   Text may slide in across an edge, but only quickly.
10. **Long enough to read:** every text with words (3 letters or more) stays on screen without a break for at least
    **1 second, and about 1 second per 3 words** (a 9-word sentence: about 3 seconds; the test allows 2.6). Numbers
    and single letters are free; so are the growing steps of a typewriter effect ("Bin", "Bina", ... as long as the
    full text stays long enough); and a label whose numbers change ("step 1 of 4", "step 2 of 4") counts as one text.
11. **No flashing:** the same text may not appear more than 3 times within one second.
12. **No text on top of text:** two different texts, both clearly visible, may not cover a quarter or more of the
    smaller one's box for 6 frames or more, and two texts one above the other need a gap of at least a fifth of the
    smaller one's size (the kit's `headingLines` places a heading and its lines for you). (A word drawn again over
    itself to highlight it is fine; a cross-fade where both are faint is fine.)

## What the film shows

13. **Steps are computed and all shown.** A film that shows a process (an algorithm, a protocol, a pipeline) runs
    the real thing in its code on its own data, gets one state per step, and exports that list as `steps` (the
    kit's `stepTrack` makes it). Then every state is on screen at least 1.5 seconds, in the list's order, with its
    own heading and no other state's text, its pointers where that state puts them, and any count such as
    "found in 3 checks" equal to the number of states.
14. **Numbers say where they come from.** The kit's charts and counters take only figures: `given(n, 'source')`
    (from the owner), `computed(n, 'how')` (worked out by the film) or `example(n)` (made up; the kit then shows
    the word "example"). A bare number stops the film. Numbers you write into your own text follow the same rule
    (the test cannot see where they come from): from the owner, computed in the code, or marked as an example.

## The look, measured

Held pictures are measured from what is drawn (every text and shape except the whole-frame background):
15. **Balance:** in a layout held 1.5 s or more, the content's middle is within 8 % of the width and 8 % of the
    height (58 px) of the frame's middle, and no empty band across the content is taller than 22 % of the height
    (158 px).
16. **Readable text:** text at full strength has a contrast of at least 3:1 (4.5:1 under 22 px) against what is
    behind it, and no shape is filled over a text after it was drawn (draw panels and highlights first).
17. **Captions say something new:** a caption (30 px or smaller, three words or more) is not made only of words
    that are already on screen in other text.

## Design rules (yours to keep; the test cannot judge them)

- **One palette** of 4 to 6 colours, kept in one place in the code. A dark ground with one or two accents reads well.
- **Eased motion:** nothing starts or stops at full speed. Use easing functions; stagger entrances.
- **System fonts only:** `"Segoe UI", system-ui, sans-serif` and `Consolas, "Cascadia Mono", monospace`. Few sizes:
  titles 48 to 72 px, labels and body 24 to 36 px, nothing under 20 px.
- **Shapes that mean something:** every shape stands for part of the subject. An icon drawn from paths must look like
  what it means at a glance (a tick is two straight strokes; a cross is two crossing strokes). If you cannot draw it
  clearly, use a word or a plain shape instead.
- **Transitions** between scenes (cross-fade, wipe, push, an element that carries over), not hard cuts.
- **Restraint:** fewer elements that move well. Hold the last frame still for at least 1.5 seconds.

## How it is checked

- `npm test` runs `test/film.test.mjs`. It loads `film/film.mjs`, checks the contract, draws every frame into a
  recording stand-in for the canvas and fails, naming the frame, the scene and the call, on any rule above. Its last
  test prints a summary: per scene, calls per frame, the layout of a held frame (content box, largest empty band)
  and every text with its size and box (x from-to, y from-to).
- `index.html` with `player.mjs` is the player. In the `preview` tool, `return window.showFrame(N)` draws frame N
  and answers `{ frame, time, scene, frames }`.
- No video file is made in the sandbox. Never try to make one.

## 3D films

A 3D film imports `film/kit/3d.mjs` (KIT.md, 3D) and draws through `film3d`: the kit renders the 3D picture and draws it
in, so rule 3 still holds for your code (never `drawImage`, `document` or `window` yourself). Export `stage` (the
`stage3d` you built). `npm test` then also runs `test/film3d.test.mjs`: 3D 1 the stage and film3d are used; 3D 2
nothing behind the camera or under the floor; 3D 3 the subject wholly in frame (or what a shot names); 3D 4 at rest
no part through the floor or another part; 3D 5 labels inside the safe area, apart, off the subject; 3D 6 each
assembly ends with its parts in place and the last frame is still; 3D 7 the camera jumps only at a `cut`; 3D 8 the
same t gives the same scene.
