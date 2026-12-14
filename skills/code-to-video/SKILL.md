---
name: code-to-video
description: Makes a short video (10 to 60 seconds) as code, drawn on a canvas, with a storyboard and tests.
when_to_use: When asked for a video, film, clip, animation, explainer or animated diagram, or to animate something.
argument-hint: what the film is about, and how long (for example "a 20-second explainer of how a hash map works")
---

# Make a film as code

The film: $ARGUMENTS

You make the film without a camera. Every frame is drawn by `renderFrame(ctx, t)` in `film/film.mjs` on a Canvas 2D
context. Nobody tidies it up after you: what your code draws is the film. Work in this order and do not skip a step.

## 1. Copy the starter files

The skill's files are in `${CLAUDE_SKILL_DIR}`. Copy its `starter` folder into the workspace with this exact shell
command:

```powershell
Copy-Item -Path '${CLAUDE_SKILL_DIR}\starter\*' -Destination $PWD.ProviderPath -Recurse -Force
```

Then check with
`Test-Path CONTRACT.md, KIT.md, film\kit\index.mjs, recipes, test\film.test.mjs, player.mjs`: it must answer
`True` six times. If the copy fails, say so with the exact error and stop.

If the workspace already has its own `package.json` or `index.html`, do not overwrite them: create a folder
`video-film`, copy into that folder instead, start every shell command with `Set-Location video-film;` and open
`video-film/index.html` in the preview.

These files are given. Never change them (`film\kit\` included). Install nothing.

The shell is PowerShell. `tail`, `head`, `grep` and `sed` do not exist; use `Select-Object -Last 40`,
`Select-Object -First 40` and `Select-String`. `Move-Item`, `Remove-Item` and `Rename-Item` refuse relative paths
here: give them the full path, for example `Remove-Item (Join-Path $PWD.ProviderPath 'old.mjs')`.

## 2. Read CONTRACT.md, KIT.md and one recipe

Read all of `CONTRACT.md` (the format and every rule `npm test` checks), all of `KIT.md` (every kit function, with
its sizes, positions and colours), and the one recipe in `recipes\` closest to your film: `title.mjs`,
`explainer.mjs` (a process computed step by step), `diagram.mjs` (boxes, arrows, a route) or `data.mjs` (bars, a
count, a line). For anything asked as 3D or three-dimensional, an object, a product, an assembly, a room or a
mechanism, start from `assembly3d.mjs` (parts assembled in order) or `object3d.mjs` (one object turned and taken
apart) and use KIT.md's 3D section: you place parts and moves; the kit does all projection, depth and shading, so
never write any of it. Do not read the kit's source or `test\film.test.mjs`: KIT.md has what the source would tell you, and
the test explains every failure in words.

## Rules for what the film shows

- **A process is computed, not drawn by hand.** For an algorithm, a protocol or a pipeline, write the real thing in
  `film.mjs`, run it on the film's data with `trace`, and build its scenes, pointers, headings, captions and counts
  from the states with `stepTrack`, as `recipes\explainer.mjs` does. Export `steps = track.manifest`; the test then
  checks that every state is shown, in order, with its own words and pointers.
- **Numbers say where they come from:** the owner gave them (`given`), the film's code worked them out
  (`computed`), or they are made up and the screen says "example" (`example`). Never present a made-up number as
  fact; this holds for numbers you write into your own text too.
- **Captions add something:** say what the viewer cannot see (what happens, why), never only the labels on screen.
- One idea per scene; the main thing near the middle, everything inside `SAFE`. Text does not move while it is read.
- The kit's roles only (`title`, `heading`, `body`, `label`, `mono`), one palette (`usePalette` once), eased
  motion, staggered groups, real transitions (`dip` only for a change of subject).
- Use the kit before drawing your own; draw panels and highlights first, then the text on them.

## 3. Write STORYBOARD.md before any code

Choose a length that fits the subject (an explainer: 20 to 40 seconds; a title: 10 to 30). Then write
`STORYBOARD.md` with:

- one line: what a viewer should understand or feel at the end;
- the recipe you start from, the palette, the kit parts you use, and where every number comes from;
- for a process: the real code you will run and the fields of each state;
- for every scene: its name, start and end in seconds, what is on screen (with x, y and sizes on 1280 x 720), what
  moves and when, the exact words on screen (or the function of a state that makes them), and how it leaves.

## 4. Write film/film.mjs

Start from the recipe: `Copy-Item recipes\<name>.mjs film\film.mjs`, then change its data, process, words, scenes
and timings to your storyboard. `film/film.mjs` (more modules under `film/` if you like) must export `meta`,
`scenes` and `renderFrame(ctx, t)`, a pure function of `t`, and `steps` when it shows a process; the recipe already
does. When you change the film, change the storyboard too.

## 5. Run the tests

Run `npm test` after every meaningful change and fix every failure. Tests 11 to 14 measure what the film shows:
its steps, balance, contrast, shapes over text, and captions. The last test prints a summary: per scene, the layout
of a held frame and every text with its size and box. Read it.

## 6. Pictures

A picture costs a lot of time; take one only when it decides something:

- when a test names a frame, look at that frame before you fix it (`{"action":"open","target":"index.html"}` once,
  then `{"action":"script","code":"return window.showFrame(N)"}` and `{"action":"picture"}`); for a 3D film its
  `look3d` lists what the pixels show wrong (blank, unlit, cut off, no WebGL): fix those first;
- when you must choose between two layouts or two palettes: look at both, choose, and write the choice and the
  reason in one line in `STORYBOARD.md`.

Do not describe frames in a file. If the script answers with `error`, fix that first.

## 7. Finish

Finish when `npm test` passes and the film matches the storyboard. Then tell the owner:

- what the film shows, scene by scene, and its length; which numbers are examples;
- how to watch it: open `index.html` in the preview and press Play (or Space; the arrow keys step one frame);
- that the film plays in the preview, and that AG1 does not make a video file of it yet.

Never try to make a video file yourself, and never install or start a browser or ffmpeg: the sandbox has neither.
