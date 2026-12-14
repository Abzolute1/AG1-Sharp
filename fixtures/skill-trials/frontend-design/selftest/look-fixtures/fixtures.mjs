// The right and wrong pages for look.html's layout checks. Each wrong page must make look() report `expect` at every
// width; each right page must report nothing. run-look.mjs writes these into the staged site and checks them.
const page = (title, body, style = '') => `<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>${title}</title>
  <link rel="stylesheet" href="../ui/tokens.css">
  <link rel="stylesheet" href="../ui/base.css">
  <script src="../ui/ui.js"></script>
  <style>${style}</style>
</head>
<body>
  <main class="container section stack gap-6">
    <h1>${title}</h1>
${body}
  </main>
</body>
</html>
`;
const card = (t) => `<article class="card"><h2 class="text-lg">${t}</h2><p class="muted">Two short lines of text in a card, for something to look at.</p></article>`;
// The kit's empty state before 2026-12-11, as both round-two skill pages had it.
const OLD_EMPTY = '.empty { padding: var(--space-12) var(--space-6); gap: var(--space-2); } .empty > .icon { width: 2rem; height: 2rem; margin-bottom: var(--space-2); }';
const FORM = '<form class="field" onsubmit="return false"><label for="n">Name</label><div class="field__row"><input class="input" id="n"><button class="btn btn--primary" type="submit">Add</button></div></form>';
const emptyState = (h) => `<div class="empty" data-empty><svg class="icon" aria-hidden="true"><use href="#i-list"/></svg><h3>${h}</h3><p>Add one with the form above. Everything you add appears here, with what it costs and who shares it.</p></div>`;
// A page that keeps one list with UI.load, with its sample data; its empty states show while the list is empty.
const KEEPS = (key) => `    <script type="application/json" id="seed">{"${key}": [{"name": "Rye"}, {"name": "Spelt"}, {"name": "Emmer"}]}</script>
    <script>const rows = UI.load('${key}', []); for (const el of document.querySelectorAll('[data-empty]')) el.hidden = rows.length > 0;</script>`;
const longText = 'A volunteer will help you choose the right tool for the job and show you how to use it safely before you take it home.';

export const FIXTURES = [
  {
    name: 'touch', expect: /Boxes touch/,
    wrong: page('Cards that touch', `    <div>${card('First')}${card('Second')}</div>`),
    right: page('Cards with a gap', `    <ul class="cards" role="list"><li>${card('First')}</li><li>${card('Second')}</li></ul>`),
  },
  {
    name: 'wide', expect: /Wider than the box it is in/,
    wrong: page('Too wide for its box', `    <section class="card narrow"><div class="row-of-days">${'<span class="badge">Mon</span>'.repeat(7)}</div></section>`,
      '.narrow { max-width: 18rem; } .row-of-days { display: grid; grid-template-columns: repeat(7, 4rem); gap: var(--space-2); }'),
    right: page('Fits its box', `    <section class="card narrow"><div class="row-of-days">${'<span class="badge">Mon</span>'.repeat(7)}</div></section>`,
      '.narrow { max-width: 18rem; } .row-of-days { display: grid; grid-template-columns: repeat(auto-fill, minmax(3.5rem, 1fr)); gap: var(--space-2); }'),
  },
  {
    name: 'ragged', expect: /end at different edges/,
    wrong: page('Uneven column', `    <section class="card half"><h2 class="text-lg">Add</h2></section>\n    <div>${card('Below, full width')}</div>`, '.half { max-width: 50%; }'),
    right: page('Even column', `    <section class="card"><h2 class="text-lg">Add</h2></section>\n    <div>${card('Below, full width')}</div>`),
  },
  {
    name: 'field-button', expect: /not on the field's line/,
    wrong: page('Button off the field', `    <form class="cluster gap-3" onsubmit="return false"><div class="field grow"><label for="n">Name</label><input class="input" id="n"></div><button class="btn" type="submit">Add</button></form>`),
    right: page('Button on the field', `    <form class="field" onsubmit="return false"><label for="n">Name</label><div class="field__row"><input class="input" id="n"><button class="btn" type="submit">Add</button></div></form>`),
  },
  {
    name: 'primaries', expect: /Two primary buttons/,
    wrong: page('Two primaries', `    <div class="cluster"><button class="btn btn--primary" type="button">Save</button><button class="btn btn--primary" type="button">Publish</button></div>`),
    right: page('One primary', `    <div class="cluster"><button class="btn btn--primary" type="button">Save</button><button class="btn" type="button">Publish</button></div>`),
  },
  {
    name: 'lone-icon', expect: /icon sits on a row of its own/,
    wrong: page('Icon above its text', `    <ul class="card stack gap-2 narrow" role="list"><li class="cluster gap-2"><svg class="icon" aria-hidden="true"><use href="#i-check"/></svg>${longText}</li></ul>`, '.narrow { max-width: 20rem; }'),
    right: page('Icon beside its text', `    <ul class="card stack gap-2 narrow" role="list"><li class="with-icon"><svg class="icon" aria-hidden="true"><use href="#i-check"/></svg>${longText}</li></ul>`, '.narrow { max-width: 20rem; }'),
  },
  {
    name: 'closed-drawer', expect: null,
    right: page('Closed drawers', `    <div class="stack gap-1">${['First question?', 'Second question?', 'Third question?'].map((q) => `<details class="disclosure"><summary>${q}<svg class="icon" aria-hidden="true"><use href="#i-chevron-down"/></svg></summary><p>${longText} ${longText}</p></details>`).join('')}</div>`),
  },
  // Density (2026-12-11). An empty state no taller than its card with three rows.
  {
    name: 'empty-state-tall', expect: /An empty state is taller than its card would be with three rows/,
    wrong: page('A tall empty state', `    <section class="card card--flush"><div class="card__header"><h2>Timers</h2></div>${emptyState('No timers yet')}</section>`, OLD_EMPTY),
    right: page('A short empty state', `    <section class="card card--flush"><div class="card__header"><h2>Timers</h2></div>${emptyState('No timers yet')}</section>`),
  },
  // One column in a wide window (checked from 1024 px).
  {
    name: 'one-column', expect: /the page is one column of \d+ boxes/, widths: [1280],
    wrong: page('A form over its list', `    <section class="card stack"><h2>Add a timer</h2>${FORM}</section>\n    <section class="card card--flush"><div class="card__header"><h2>Your timers</h2></div>${emptyState('No timers yet')}</section>\n${KEEPS('timers')}`),
    right: page('A form beside its list', `    <div class="split"><section class="card stack"><h2>Add a timer</h2>${FORM}</section>\n    <section class="card card--flush"><div class="card__header"><h2>Your timers</h2></div>${emptyState('No timers yet')}</section></div>\n${KEEPS('timers')}`),
  },
  // Several windows tall while empty.
  {
    name: 'empty-page', expect: /Empty, the page is \d+ px tall/,
    wrong: page('Every section empty', `${['People', 'Expenses', 'Balances', 'Payments', 'Receipts', 'Notes', 'History', 'Shared links', 'Trips', 'Reminders'].map((h) => `    <section class="card card--flush"><div class="card__header"><h2>${h}</h2></div>${emptyState(`No ${h.toLowerCase()} yet`)}</section>`).join('\n')}\n${KEEPS('trip')}`),
    right: page('One empty state', `    <div class="split"><section class="card stack"><h2>Add a person</h2>${FORM}</section>\n    <section class="card card--flush"><div class="card__header"><h2>People</h2></div>${emptyState('No one on the trip yet')}</section></div>\n${KEEPS('trip')}`),
  },
  // The two round-two skill pages rebuilt: their layout, the old kit's empty state, their data kept with UI.load.
  {
    name: 'r2-split', expect: [/the page is one column of \d+ boxes/, /An empty state is taller/, /Empty, the page is \d+ px tall/], widths: [1280],
    wrong: page('Split the bill', `    <div class="grid min-10">${['Total spent', 'People on the trip', 'Even split per person'].map((t) => `<div class="stat card"><p class="stat__label">${t}</p><p class="stat__value">0</p></div>`).join('')}</div>
    <section class="card stack"><h2>People</h2>${FORM}${emptyState('No one on the trip yet')}</section>
    <section class="card stack"><div class="cluster"><h2>Expenses</h2><button class="btn" type="button" disabled>Add expense</button></div>${emptyState('Add people first')}</section>
    <section class="card stack"><h2>Balances</h2><p class="text-sm">What each person paid minus their share.</p>${emptyState('Nothing to balance yet')}</section>
    <section class="card stack"><h2>Settle up</h2><p class="text-sm">The fewest payments that clear every balance.</p>${emptyState('Nothing to settle yet')}</section>
${KEEPS('trip')}`, OLD_EMPTY),
    right: page('Split the bill', `    <section class="card" aria-label="Trip totals"><div class="cluster gap-8">${['Total spent', 'People on the trip', 'Even split per person'].map((t) => `<div class="stat"><span class="stat__label">${t}</span><span class="stat__value">0</span></div>`).join('')}</div></section>
    <div class="split"><section class="card stack"><h2>People</h2>${FORM}</section>
    <div class="stack gap-6"><section class="card card--flush"><div class="card__header"><h2>Expenses</h2></div>${emptyState('No one on the trip yet')}</section>
    <section class="card"><h2>Balances</h2><p class="muted">Who owes whom appears here once two people share an expense.</p></section></div></div>
${KEEPS('trip')}`),
  },
  {
    name: 'r2-timers', expect: [/the page is one column of \d+ boxes/, /An empty state is taller/], widths: [1280],
    wrong: page('Kitchen timers', `    <section class="card stack"><h2>Add a timer</h2>${FORM}</section>
    <div class="cluster cluster--between"><h2>Your timers</h2><span class="text-sm muted">No timers yet</span></div>
    <section class="card">${emptyState('No timers yet')}</section>
${KEEPS('timers')}`, OLD_EMPTY),
    right: page('Kitchen timers', `    <div class="split"><section class="card stack"><h2>Add a timer</h2>${FORM}</section>
    <section class="card card--flush"><div class="card__header"><h2>Your timers</h2></div>${emptyState('No timers yet')}</section></div>
${KEEPS('timers')}`),
  },
];
