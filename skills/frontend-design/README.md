# frontend-design (bundled skill): notes for maintainers

Shipped with the skill (the gate copies the whole folder) but not given to the model, which gets `SKILL.md`'s body
and copies `starter/` into its workspace with the command step 1 gives (`${CLAUDE_SKILL_DIR}` is the folder the Host
stages for the session).

## Files

| File | What it is | Reaches the model |
| --- | --- | --- |
| `SKILL.md` | Front matter and the model's instructions: pick a recipe by its name and start `site\index.html` from it in one command (`npm run page`), read `DESIGN.md`, write `PLAN.md`, build (data with `UI.load`/`UI.save` and a seed), run `npm test`, `lookAll` after the last change until it finds nothing, two pictures, use the page by script; the design rules; what to do in a project with its own framework. Uses `$ARGUMENTS` and `${CLAUDE_SKILL_DIR}`. | body |
| `README.md` | These notes. | no |
| `starter/DESIGN.md` | Cheat sheet: every token and class in a line, and the data the page keeps. | copied |
| `starter/site/ui/tokens.css` | The tokens, the only file with raw colours. Each colour is `light-dark(LIGHT, DARK)`; `color-scheme: dark light` on `:root` follows the system, `[data-theme]` overrides it. | copied |
| `starter/site/ui/base.css` | Reset, type, focus ring, layout primitives (`.split`: form beside what it makes from 960 px) and every component with its states. `.empty` is bounded: no taller than its card with three rows. | copied |
| `starter/site/ui/ui.js` | Helpers (classic script, loaded first in `<head>` without `defer`): icon sprite, theme, dialog, tabs, toast, busy button, field errors, mobile navigation; `UI.load(key, empty)` and `UI.save(key, value)` (localStorage, or the page's `<script type="application/json" id="seed">` for `?seed=1`, the empty value for `?seed=0`; neither saves); `UI.errors` records the page's script errors from the first line, for `look.html`. | copied |
| `starter/recipes/*.html` | Five pages of one fictional bakery, named for what they are: `small-tool` (form, list, summary; two columns from 960 px), `list-detail-app`, `numbers-dashboard`, `settings-form`, `landing-page`. The three that keep data (`small-tool`, `list-detail-app`, `settings-form`) load it with `UI.load` and carry a seed; the dashboard and the landing page show fixed content and keep nothing. | copied |
| `starter/look.html` | `look(page, theme, width)` and `lookAll(page)`: below. | copied |
| `starter/new-page.mjs` | `npm run page -- <recipe> [name]`: writes `site\<name>.html` from a recipe, never overwrites, prints what to replace. | copied |
| `starter/package.json` | `npm run page`; `npm test` = `node --test --test-reporter=spec test/page.test.mjs`. | copied |
| `starter/test/page.test.mjs` | The static checker (below). `node test/page.test.mjs <folder>` checks another folder; default `site`. | copied |

Everything else is in `fixtures\skill-trials\frontend-design\`, not installed with the skill:

| Path | What it is |
| --- | --- |
| `selftest/run-selftest.mjs` | Proves the checker: the recipes, the gallery and a small page pass; one page per fault fails with its message. |
| `selftest/run-look.mjs` | Proves `look.html` in headless Edge: a wrong and a right fixture per check (`look-fixtures/fixtures.mjs`), the round-two pages, `lookAll` itself, the recipes empty and filled, the gallery. Run from PowerShell. |
| `selftest/look-fixtures/round2/` | The two round-two skill pages as the model made them (fd-03-b `split.html`, fd-04-a `timers.html`) with that day's kit. |
| `selftest/shoot.mjs`, `browser.mjs`, `kit.mjs` | Pictures (`--kit`, or `--site <folder> [--seed] [--look]`), the headless Edge base, where the kit is. |
| `selftest/gallery.html`, `icons.html`, `seeded.html` | Every component and state; every icon; six known faults for `look.html`. They link `../starter/site/ui/` and are staged next to the kit's `ui/`. |
| `trials/` | Round two's driver (`Run-FrontendTrials.ps1`, machine paths of the AG1-dev box), scorer (`Score-Round2.ps1`, `fd-metrics.mjs`), function scripts (`fn/`) and reference pages (`fn/ref/`). The runs themselves stay in `artifacts\frontend-design\runs` (git-ignored). |

Size (2026-12-11): 15 files, 191,495 bytes; `starter/` 175,603 bytes. `SKILL.md` 5,162 bytes.

## The data a page keeps, and the seed

The look must see the page as a first visitor does and as a person using it does. A page keeps its data with
`UI.load`/`UI.save`, and carries sample data in `<script type="application/json" id="seed">` before its script.
`page.html?seed=0` starts it empty, `page.html?seed=1` filled; neither writes to storage. `npm test` fails, without a
browser, while a page uses `localStorage`, `sessionStorage` or `indexedDB` itself; shows an empty state from its
script without `UI.load`; calls `UI.load` without a seed; has a seed that is not JSON, lacks a key `UI.load` asks for,
has fewer than three entries in a list or an empty value; or puts the seed after the script that reads it. A seed
still holding a recipe's sample entries counts as recipe words. What the static test cannot know is whether the page
draws itself from what `UI.load` returns: `lookAll` checks that (the filled page must differ from the empty one).

## What `look.html` measures

`look(page, theme, width)` loads the page in an iframe at that width (window heights 812, 1024 and 800), sets the
theme and returns what it measured: sideways scrolling and its cause, text cut off, text over text, low contrast as
rendered, targets under 24 px at phone width, images and icons that did not load, ui.js not running, script errors
(`UI.errors` from the page's first line, then the window's), boxes touching, a box wider than its box, boxes in one
column with different edges, a button off its field's line, two primaries in one view, an icon alone above its text,
and since 2026-12-11:

- an empty state (`.empty`, `.empty-state`) taller than 192 px, three list rows of 64 px;
- from 1024 px, the page's boxes (two or more, 120 px tall or more, outside header, nav, aside and footer) one under
  the other with nothing beside them, the column under 55% of the window or under 30% of its area holding text,
  fields, buttons or pictures;
- a page that keeps data, shown empty with an empty state, taller than two windows.

`lookAll(page)` looks at `page?seed=0` and `page?seed=1`, each dark and light at 1280, 768 and 375 (12 looks), and
says so in `looked`; a page that calls no `UI.load` is looked at once per view (6 looks). It also reports a seed that
fills nothing. It returns only what was found.

Calibration (1280 dark, window 800): the round-two bill splitter as made is one column of 4 boxes, 1,088 px wide,
9% filled, 1,805 px tall empty (2.3 windows; 2.6 at 375); its empty states 217 px. The timers page: 2 boxes, 15%
filled, an empty state of 273 px. The `small-tool` recipe empty: 800 px at 1280 (1.0 window), 994 px at 375 (1.2).
The `settings-form` recipe is one column beside its section navigation, which is why a side `nav` counts as using the
width.

## The look gate in the Host, and what it already has

The check that cannot be skipped is the Host's `look` check on goals (branch `look-gate-wv2`, 33f8a53e, work in
progress, not merged here): an off-screen WebView2 the Host starts in its own job reads the pages the owner pinned at
375, 768 and 1280, dark and light. Of the kit's checks it already has: sideways overflow, clipped text, text over
text, contrast, images that did not load, script errors (as console errors) and failed requests, and the six layout
faults (touch, wide, ragged, field, primary, icon), plus unnamed controls, which the kit leaves to `npm test`. It does
not have: targets under 24 px, a missing kit icon or ui.js not running (except as a console error), the empty and
filled states (whether a pinned page may carry `?seed=1` is not settled there), and the three checks of 2026-12-11.

## Why there is no browser in `npm test`

The model's `npm test` runs inside the workspace's AppContainer. The record of 2026-12-08 (`handoff.md` §10.9):
inside the strict container Chrome failed creating its Crashpad pipe (access denied) and Edge's headless capture
failed or hung, giving a blank frame. The capture that later worked (§10.10, with `--no-sandbox`) was a supervised
run, which `build/Invoke-DevSupervisedRun.ps1` starts with `--access full-access`; the record does not say that it
ran contained. Not tried again here (no AG1 goals were started). The Host's look gate starts its WebView2 outside the
container. So the kit's own test checks only what needs no browser, and `lookAll` runs in the `preview` tool.

## Self-tests

```powershell
node fixtures\skill-trials\frontend-design\selftest\run-selftest.mjs [--out <folder>] [case ...]   # the checker, about 20 s
node fixtures\skill-trials\frontend-design\selftest\run-look.mjs                                   # look.html, headless Edge, from PowerShell
node fixtures\skill-trials\frontend-design\selftest\shoot.mjs --kit --out <folder>                 # pictures of the kit
node fixtures\skill-trials\frontend-design\selftest\shoot.mjs --site <ws>\site --seed --out <folder>  # a trial's pages, empty and filled
```

When you change a check, change or add its case. Edge exits at start when launched from Git Bash on this machine.

## What the checker checks

Per page: doctype, `lang`, charset, viewport (and zoom allowed), a real title, tokens linked before base, ui.js
loaded (without `defer`) when icons or helpers are used, no `data-theme` hard-coded; the data rules above; unique ids
and every `for`/`aria-*` reference resolving; `alt` on images; inline SVG hidden or named; `#i-` icons that exist; a
label for every field, a name for every button and link, `type` on buttons in forms, no `href="#"`, named dialogs,
`<th>` in tables, no positive tabindex, no clickable `div`; one `h1` and no skipped heading level, no empty heading;
nothing loaded from the network, every local file and `#anchor` that is linked exists; colours, font sizes, families,
spacing, radii and durations only from the tokens, every `var(--x)` defined; at most 5 elements with a `style`
attribute; every class defined; no filler text; no sentence or sample entry of a recipe left. Tokens: every colour in
`light-dark()` with two values, the `color-scheme` rules kept, and 41 contrast pairs per theme.

## What the bundling mechanism provides

`${CLAUDE_SKILL_DIR}` is the session's staged copy of this folder (readable in every tier container); `$ARGUMENTS` is
replaced; `README.md` does not reach the model (`SkillFolderRule`); the `preview` tool (open, script, picture with
`full`, console) and Node 22 or later for `npm test`. Limits: 500 files and 8 MiB per skill, no links.
