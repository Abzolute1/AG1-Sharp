# The kit (site/ui/)

Keep the recipe's `<head>` (tokens.css, base.css, ui.js without `defer`). Your own CSS: one `<style>` block, tokens only.

## Tokens (every colour has a dark and a light value)
- Surfaces: `--bg` page, `--surface` cards, bars; `--surface-2` hover, inset; `--field` inside inputs.
- Lines: `--border` dividers; `--border-strong` input and control edges.
- Text: `--text`; `--muted` secondary; `--faint` disabled only; `--link` accent-coloured text.
- Accent: `--accent` primary fill, focus; `--accent-hover`; `--accent-text` text on accent; `--accent-soft` selected background.
- Meaning: `--success --warning --danger --info` text and icons; `--success-soft` etc. their backgrounds. `--backdrop`.
- Type: `--font`, `--mono`; `--text-sm` 13, `--text-md` 15 body, `--text-lg` 18, `--text-xl` 22-28, `--text-2xl` 32-48 hero;
  `--weight-regular|medium|bold`; `--leading`, `--leading-tight`.
- Space: `--space-1` 4, `-2` 8, `-3` 12, `-4` 16, `-5` 20, `-6` 24, `-8` 32, `-10` 40, `-12` 48, `-16` 64, `-20` 80.
- `--radius-sm` 6, `--radius` 8, `--radius-lg` 12, `--radius-full`; `--shadow-1|2|3`.
- Motion: `--dur-fast`, `--dur`, `--dur-slow` (0 with reduced motion), `--ease`, `--ease-in-out`.
- `--control-h` 36 px (`-sm`, `-lg`), `--topbar-h`, `--sidebar-w`, `--page-w`, `--prose-w`, `--focus-ring`.

## Layout
- `.container` page column; `.section` band padding; `.center` narrow centred column; `.prose` readable width.
- `.stack` column, `.cluster` wrapping row (`--between`, `--end`), `.grid` responsive columns (`.min-10`, `.min-20` wider),
  `.with-sidebar` side + main, wraps; `.split` a tool: the form left, what it makes right, from 960 px (one column
  below); `.grow` takes the rest. Gaps: `.gap-1 -2 -3 -4 -6 -8 -12`.
- `.with-icon` an icon and its text (never `.cluster`: it wraps the icon away). `ul.cards` a list of cards (gaps;
  `.list` is for rows with rules). Neighbours of one height: `.fill` on each, `.push` on what goes to the bottom.
- Page blocks sit in a `.stack`: boxes never touch.
- `.hide-sm` / `.show-sm`: hidden / only shown under 768 px.

## Text
One `h1`, then `h2`, `h3`. `.display` hero line, `.title` big heading, `.lead` intro, `.eyebrow` above a heading,
`.muted`, `.text-sm`, `.text-lg`, `.mono` code only, `.num` numbers in columns, `.tabular` other figures (IDs, times), `.truncate`, `.visually-hidden`, `.skip-link`.

## Components
- `<button class="btn" type="button">`: `--primary` (one per view), `--ghost`, `--danger`, `--sm`, `--lg`,
  `--icon` (needs `aria-label`), `--block`; `disabled`; busy `aria-busy="true"` or `UI.busy(button, true)`.
- `.field` > `label` + `.input` + `.field__help` (linked by `aria-describedby`); error: `UI.fieldError(input, 'What to do')`
  (`aria-invalid` + `.field__error`). Field with its button: `label` + `.field__row` > `.input` + `.btn`. `.select`, `.textarea`, `.input-group` (icon + input), `.label`.
- `label.check` > checkbox or radio + `<span>` (`.check__text` with `<small>` help); `label.switch` > `input role="switch"`
  + `<span>`; `fieldset.group` > `legend`.
- `.card` (`--flush`, `__header`, `__body`, `__footer`, `--link`). `.stat` (`__label`, `__value`, `__delta--up|--down`). Cards in one row carry the same parts (a sparkline in all or none).
- `<div class="table-wrap"><table class="table">`, `<th scope="col">`; empty: `<td class="empty-cell" colspan="N"><div class="empty">`.
- `.badge` (`--accent --success --warning --danger --info`), `.dot`, `.avatar` initials (`--sm`, `--lg`), `.spinner`.
- `.alert` (`--info --success --warning --danger`): icon first, `.alert__title`.
- States: `.empty` (icon, heading, one or two short lines, one button at most; `.empty--error`): no padding of your own,
  never taller than three rows of its list; one empty state per list. `.skeleton` (`--title`, `--block`).
- `.topbar` (`__brand`, `__nav` links with `aria-current="page"`, `__end`). `.sidenav` icon links, `.sidenav__label`.
- App shell: `.shell` > `.topbar` + `.shell__side` + `.shell__main`; on phones a `.nav-toggle` button (`data-nav-toggle`)
  opens the side.
- `.list` > `li` > `.list__item` (an `<a>` gets hover; `aria-current="true"` = selected).
- Tabs: `.tabs` `role="tablist"`, `<button role="tab" aria-controls aria-selected>`, `role="tabpanel"`; ui.js does the keys.
- `dialog.dialog` (`aria-labelledby` its h2; `__header`, `__body`, `__footer`): `data-open="its id"` opens, `data-close`
  closes (its `value` becomes `returnValue`).
- `UI.toast('Saved.', { tone: 'success' })` (info, success, warning, danger). Tooltip `data-tip="Copy link"`.
- `.pagination` (`<nav>`, `<ol>` of links, `aria-current="page"`). `details.disclosure` with a chevron icon.
- Charts: `.bars` > `.bars__col` `style="--v: 60%"` > `.bars__track` (`.bars__value`, `.bars__bar`) + `.bars__label`;
  `.bars__col--mark` highlights one (see numbers-dashboard.html). `.spark` SVG `<polyline>`. No SVG text: it shrinks; words in HTML.

## Data the page keeps
- `let items = UI.load('items', [])` reads what was saved (or the empty value); `UI.save('items', items)` keeps it and
  returns false when the browser would not (say so with a toast). Never use localStorage yourself.
- Sample data, before the page's script: `<script type="application/json" id="seed">{"items": [ ... ]}</script>`, three
  or more entries a person using the page would have. `page.html?seed=1` shows the page filled with it, `?seed=0` empty;
  neither saves anything. Draw the page from what `UI.load` returns, so both look right.

## Icons
`<svg class="icon" aria-hidden="true"><use href="#i-NAME"/></svg>` (`.icon--sm`, `.icon--lg`): check x plus minus
chevron-down chevron-up chevron-left chevron-right arrow-left arrow-right arrow-up arrow-down search menu more settings
user home grid list bell mail send calendar clock chart folder file code info help alert check-circle
x-circle edit trash copy link external download upload filter eye lock logout star sun moon. Draw none yourself.

## Theme
Pages follow the system theme; never put `data-theme` in HTML. An empty `.btn--icon` with `data-theme-toggle` switches it.
Brand colour: change `--accent`, `--accent-hover`, `--accent-soft`, `--link` in `ui/tokens.css`, both halves of
`light-dark(LIGHT, DARK)`; `npm test` checks the contrast.
