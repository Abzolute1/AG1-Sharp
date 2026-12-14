# code-to-video (bundled skill): notes for maintainers

Shipped with the skill (the gate copies the whole folder) but not given to the model, which gets `SKILL.md`'s body
(about 1,550 tokens) with `$ARGUMENTS` (what the film is about) and `${CLAUDE_SKILL_DIR}` (the session's staged copy
of this folder, readable in the sandbox) put in. Step 1 copies `starter\*` into the workspace with `Copy-Item`.
In the skills list of a request's tail the skill takes one line of 214 characters.

## Files

| File | What it is | Reaches the model |
| --- | --- | --- |
| `SKILL.md` | Front matter and the instructions: copy the starter, read the contract, kit and one recipe, storyboard, film, `npm test`, pictures only when a test names a frame or a choice is made, finish. | body |
| `README.md` | These notes. | no |
| `starter/CONTRACT.md` | The film's contract: format limits, `renderFrame` rules, text rules, steps and figures, the measured look (balance, contrast, captions), and the few rules no test can check. | copied into the workspace |
| `starter/KIT.md` | Every kit function with its signature, sizes, positions and the palette's colours, so the model need not read the kit's source. | copied |
| `starter/film/kit/*.mjs` | The kit: time, theme (three palettes, roles, safe area), layout, text, marks, components (`headingLines` included), scenes and transitions, `timeline`, `trace` and `stepTrack` (a process computed into timed states, exported as `steps`), figures (`given`, `computed`, `example`), `readable` text colours. Canvas 2D only, pure, no build step. | copied |
| `starter/recipes/*.mjs` | Four complete films from the kit: title, binary search with `trace` and `stepTrack`, diagram walk-through, data story from figures. | copied |
| `starter/index.html`, `starter/player.mjs` | The player: Play, Space, arrow keys; `window.showFrame(N)` for the `preview` tool; `?frame=N` for the renderer. | copied |
| `starter/package.json` | `npm test` = `node --test test/film.test.mjs`. | copied |
| `starter/test/film.test.mjs` | The tests: a recording stand-in for the Canvas 2D context; every frame drawn into it and measured. | copied |

A session needs Node 22 or later and nothing else: no network, no `npm install`, no browser. Everything for
maintainers lives in `fixtures\skill-trials\code-to-video\`, so it is not installed with the skill:

| Path under `fixtures\skill-trials\code-to-video\` | What it is |
| --- | --- |
| `selftest/run-selftest.mjs` | Proves the tests: films that must pass and one film per failure kind that must fail with the right message; step faults of c2v-003 and c2v-006's recap seeded into the recipes; a right and a wrong example of each measured check; every recipe passes; the earlier films (c2v-001 to c2v-006, reference; skipped when absent) give their recorded findings and none on frames read clean by eye; then the kit unit tests. |
| `selftest/kit.test.mjs` | Kit unit tests: deterministic, finite, context restored; layout; palettes readable; one arrow head; `stepTrack` slots, pointers, manifest; `cellsLayout`; figures; `headingLines`. |
| `selftest/gallery.html` | Every kit part animating (serve the repository root over http). |
| `render/render.mjs` | The owner's exporter: `node <source>\fixtures\skill-trials\code-to-video\render\render.mjs <workspace>` writes `video\film.mp4` (ffmpeg on PATH) or PNG frames and a contact sheet. Needs Edge or Chrome; run from PowerShell. |
| `trials/Start-CodeToVideoTrial.ps1` | Starts a trial through the dev supervised runner: a fresh workspace with the skill under `.skills\`, the goal from `SKILL.md`. Machine paths of the AG1-dev box. |

## Limits the tests enforce

1280 x 720, 30 fps, 10 to 60 s, 3 to 8 scenes of at least 2 s, at least 5 drawing calls per frame, about 67 ms per
frame. Held text at least 48 px from the edges, on screen long enough to read (1 s and 1 s per 3.5 words), not
flashing, not on top of other text or closer than a fifth of the smaller size above or below it. Imports only under
`film/`. Steps (test 11): every exported state 45 frames or more, in order, no other state's text, pointers within
10 px, counts equal to the list. Balance (12): in a layout held 45 frames, content middle within 8 % of the frame's
middle and no inner empty band over 22 % of the height. Contrast (13): 3:1, or 4.5:1 under 22 px, no fill over text.
Captions (14): not only words already on screen. Thresholds were set on the earlier films; see the self-test cases.

Test 12 measures the middle of the content and the empty bands inside it, not the outer margins alone: c2v-006's
recap (content y 138 to 525) has 195 px free below and 138 px above, its middle 29 px above the frame's (limit 58),
which the test rightly passes; its fault was the heading 3 px over the list, which test 10 now fails.

## Self-test

```powershell
node fixtures\skill-trials\code-to-video\selftest\run-selftest.mjs               # all cases (about a minute)
node fixtures\skill-trials\code-to-video\selftest\run-selftest.mjs steps layout  # some
node fixtures\skill-trials\code-to-video\selftest\run-selftest.mjs --skip slow --out <folder>
node --test fixtures\skill-trials\code-to-video\selftest\kit.test.mjs           # kit unit tests only
```

Case workspaces go under `%TEMP%\code-to-video-selftest\<case>\` with `output.txt`. When you change a check, change
or add its case.
