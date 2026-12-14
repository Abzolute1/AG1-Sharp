---
name: frontend-design
description: Builds web pages and small web apps in plain HTML, CSS and JavaScript from a tested kit, and looks at them in both themes at three widths.
when_to_use: When asked for a web page, website, dashboard, form, or a web app or tool with a user interface, or to make a page look better.
argument-hint: what the page or app is for and who uses it (for example "a dashboard for a small bakery's weekly orders")
---

# Build a web page that looks finished

The page: $ARGUMENTS

**A mockup is not a page.** When the owner asks for a mockup, a sketch or a first look at one part (a card, a
dialog, a form) and not for a page to keep, and you have the `mockup` tool: copy nothing and write no files. Call
`mockup` once per mockup, each with its own name: they show side by side on the owner's board, and the same name
replaces the one before. The design rules below hold there too. Then stop; the owner chooses. Build the page (the
steps below) when they ask for it.

Nobody tidies up after you: what you build is what the owner sees, dark theme first. Work in this order.

## 1. Copy the kit and start from a recipe

Pick the recipe whose name fits the request:
- `small-tool`: one screen that does one job: a form, the list it makes, a summary (a bill splitter, timers, a tracker).
- `list-detail-app`: side navigation, a list, and the selected item's detail.
- `numbers-dashboard`: figures, a chart and a table to read.
- `settings-form`: a long form of settings.
- `landing-page`: a public page that explains and invites.

Then run this one shell command, with your recipe's name at the end:

```powershell
Copy-Item -Path '${CLAUDE_SKILL_DIR}\starter\*' -Destination $PWD.ProviderPath -Recurse -Force; npm run page -- small-tool
```

It copies the kit and writes `site\index.html` from the recipe: a working page in the kit's style. You change it; you
never start a page from an empty file. If the command fails, say so with the exact error and stop. More pages:
`npm run page -- settings-form account` writes `site\account.html`.

Never change `site\ui\`, `look.html` or `test\`, except the colour values in `site\ui\tokens.css`. Install nothing;
there is no network, so no CDN, web fonts or packages. The shell is PowerShell: no `tail`, `head`, `grep` or `sed`.

**A project that already has a framework or a design system** (React, Vue, Svelte, Tailwind or its own components):
use the project's own parts. Copy the kit into `design-kit` instead (`-Destination (Join-Path $PWD.ProviderPath
'design-kit')`, without `npm run page`), follow the rules below and look at the pages the same way (step 5).

## 2. Read DESIGN.md, then write PLAN.md

Read all of `DESIGN.md`. Do not read the CSS or the test: the test explains every failure in words.

Then write a short `PLAN.md`: who the page is for and the one thing they should do; for each page, its sections from
top to bottom with the real headings and words, its one primary action, and its states (empty, filled, error, long
text). For an app: what each button does, and what is kept where.

## Design rules

- One primary action per view (`.btn--primary`), the empty state included; everything else is a plain or ghost
  button or a link.
- Spacing, type and colour only from the tokens. Boxes never touch; boxes in one column share both edges.
- Use the width: from 960 px the form sits beside what it makes (`.split`), as in `small-tool`. One short empty state
  per list.
- Real content: the owner's words, or specific, plausible words. Never invent customers, numbers, quotes, addresses
  or opening hours; when you do not know a fact, leave it out or ask.
- Every state is designed: empty, filled, error, long text (a 60-character name must wrap), disabled.
- One `h1`, headings in order, a label for every field, a name for every button, at least 24 px to tap.
- Icons only from the kit (`#i-NAME`), next to words that mean the same.

## 3. Build

Change `site\index.html` to the plan: replace every word, item and number, remove sections the plan does not need,
and change its script to do what the plan says. Keep its `<head>` lines. Your own CSS goes in its one `<style>` block,
using only tokens. Keep data with `UI.load` and `UI.save`, and put three or more realistic entries in the page's
`seed` script, as the recipe does.

## 4. Run the checker

Run `npm test` after every meaningful change and fix every failure. It fails while any sentence or sample entry of
the recipe is still on a page.

## 5. Look at the page after your last change

The checker cannot see the page. With the `preview` tool:

1. `{"action":"open","target":"look.html"}`, then `{"action":"script","code":"return lookAll('site/index.html')"}`.
   It looks at the page empty and filled with its sample data, dark and light, at 1280, 768 and 375. Fix every item
   it lists and call it again until it finds nothing.
2. Take `{"action":"picture","full":true}`, then `look('site/index.html?seed=1', 'dark', 1280)` and another picture.
   Fix anything a person would see as broken or unfinished.
3. Use it: open `site/index.html`, read `{"action":"console"}` (no errors), and with `script` do what a person
   would: submit an empty form, add an item, change it, delete it, reload and check it was kept, empty the list.
   Every button must do what it says.
4. If you changed a file after your last `lookAll`, call `lookAll` again.

## 6. Finish

Finish when `npm test` passes, `lookAll` found nothing after your last change, and every action worked. Make your last
`preview` call `{"action":"open","target":"site/index.html"}`: the owner's pane then shows the page, not the looking
tool. Tell the owner what you built, which file to open (`site\index.html`), what each action does, and anything you
did not do or check.
