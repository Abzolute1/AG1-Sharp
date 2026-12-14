// Generates exercise 14-long-tally: one project with interacting faults and a feature to add.
//   node mk-long.mjs <exercise folder>
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

const e = process.argv[2];
fs.rmSync(e, { recursive: true, force: true });
const w = (rel, text) => { const p = path.join(e, rel); fs.mkdirSync(path.dirname(p), { recursive: true }); fs.writeFileSync(p, text); };

// ---------------------------------------------------------------- source files
const csvShipped = `// One line of comma-separated values. See SPEC.md, "Ledger file".
export function parseLine(line) {
  return line.split(',').map((field) => field.trim());
}
`;
const csvRef = `// One line of comma-separated values, with quoted fields. See SPEC.md, "Ledger file".
export function parseLine(line) {
  const fields = [];
  let field = '';
  let quoted = false;
  for (let i = 0; i < line.length; i++) {
    const ch = line[i];
    if (quoted) {
      if (ch === '"' && line[i + 1] === '"') { field += '"'; i++; }
      else if (ch === '"') quoted = false;
      else field += ch;
    } else if (ch === '"') quoted = true;
    else if (ch === ',') { fields.push(field.trim()); field = ''; }
    else field += ch;
  }
  fields.push(field.trim());
  return fields;
}
`;
const moneyShipped = `// Amounts such as 'CHF 12.50' or '12.50'. See SPEC.md, "Amounts".
export function parseAmount(text) {
  const parts = text.trim().split(/\\s+/);
  const number = parts.find((part) => part !== '' && !Number.isNaN(Number(part)));
  return { code: parts.length === 1 ? 'EUR' : parts[0], value: Number(number) };
}
`;
const moneyRef = `// Amounts such as 'CHF 12.50', '12.50 CHF' or '12.50'. See SPEC.md, "Amounts".
export function parseAmount(text) {
  const parts = text.trim().split(/\\s+/);
  const number = parts.find((part) => part !== '' && !Number.isNaN(Number(part)));
  const code = parts.find((part) => /^[A-Z]{3}$/.test(part)) ?? 'EUR';
  return { code, value: Number(number) };
}
`;
const RATES = { EUR: 1, CHF: 1.06, USD: 0.92, GBP: 1.17, SEK: 0.088, NOK: 0.085, DKK: 0.134 };
const rates = `// Euro value of one unit of each currency. See SPEC.md, "Rates".
const RATES = ${JSON.stringify(RATES, null, 2).replace(/"(\w+)":/g, '$1:')};

export function rateOf(code) {
  if (Object.hasOwn(RATES, code)) return RATES[code];
  console.warn(\`no rate for \${code}, using 1\`);
  return 1;
}
`;
const roundShipped = `// Rounds a number of cents to a whole cent. See SPEC.md, "Euro cents".
export function roundHalfEven(x) {
  return Math.round(x);
}
`;
const roundRef = `// Rounds a number of cents to a whole cent, halves to the even neighbour. See SPEC.md, "Euro cents".
export function roundHalfEven(x) {
  const r = Math.round(x);
  return Math.abs(x % 1) === 0.5 && r % 2 !== 0 ? r - 1 : r;
}
`;
const roundAway = `// Rounds a number of cents to a whole cent, halves away from zero.
export function roundHalfEven(x) {
  return Math.sign(x) * Math.round(Math.abs(x));
}
`;
const ledger = `import { parseLine } from './csv.mjs';
import { parseAmount } from './money.mjs';
import { rateOf } from './rates.mjs';
import { roundHalfEven } from './round.mjs';

// The entries of a ledger file. See SPEC.md, "Ledger file".
export function loadLedger(text) {
  const entries = [];
  for (const line of text.split(/\\r?\\n/).slice(1)) {
    if (line.trim() === '') continue;
    const [date, payee, category, amount] = parseLine(line);
    if (!amount) continue; // a note
    const { code, value } = parseAmount(amount);
    if (!Number.isFinite(value)) continue; // no number: a note
    entries.push({ date, payee, category, cents: roundHalfEven(value * rateOf(code) * 100) });
  }
  return entries;
}
`;
const ledgerJoined = `import { parseLine } from './csv.mjs';
import { parseAmount } from './money.mjs';
import { rateOf } from './rates.mjs';
import { roundHalfEven } from './round.mjs';

// The entries of a ledger file. A payee may contain commas: the fields between the date and the last two are the payee.
export function loadLedger(text) {
  const entries = [];
  for (const line of text.split(/\\r?\\n/).slice(1)) {
    if (line.trim() === '') continue;
    const fields = parseLine(line);
    const date = fields[0];
    const amount = fields[fields.length - 1];
    const category = fields[fields.length - 2];
    const payee = fields.slice(1, -2).join(', ').replace(/"/g, '');
    if (!amount) continue;
    const { code, value } = parseAmount(amount);
    if (!Number.isFinite(value)) continue;
    entries.push({ date, payee, category, cents: roundHalfEven(value * rateOf(code) * 100) });
  }
  return entries;
}
`;
const reportShipped = `import { loadLedger } from './ledger.mjs';

// Totals per category, in cents, in the order categories first appear. See SPEC.md, "Report".
export function categoryTotals(entries) {
  const totals = new Map();
  for (const entry of entries) totals.set(entry.category, (totals.get(entry.category) ?? 0) + entry.cents);
  return totals;
}

export function report(text) {
  const out = [];
  let all = 0;
  for (const [category, cents] of categoryTotals(loadLedger(text))) {
    out.push(\`\${category.toLowerCase()}: \${(cents / 100).toFixed(2)}\`);
    all += cents;
  }
  out.push(\`Total: \${(all / 100).toFixed(2)}\`);
  return out.join('\\n');
}
`;
const reportRef = reportShipped
  .replace('for (const entry of entries) totals.set(entry.category, (totals.get(entry.category) ?? 0) + entry.cents);',
    'for (const entry of entries) {\n    const key = entry.category.toLowerCase();\n    totals.set(key, (totals.get(key) ?? 0) + entry.cents);\n  }')
  .replace('${category.toLowerCase()}:', '${category}:');
const summaryRef = (tie) => `// The monthly summary. See SPEC.md, "Monthly summary".
export function monthlySummary(entries) {
  const months = new Map();
  for (const entry of entries) {
    const month = entry.date.slice(0, 7);
    if (!months.has(month)) months.set(month, []);
    months.get(month).push(entry);
  }
  return [...months.keys()].sort().map((month) => {
    const list = months.get(month);
    const byCategory = new Map();
    let cents = 0;
    for (const entry of list) {
      cents += entry.cents;
      const key = entry.category.toLowerCase();
      byCategory.set(key, (byCategory.get(key) ?? 0) + entry.cents);
    }
    const [top] = [...byCategory].sort((a, b) => b[1] - a[1] || ${tie})[0];
    return { month, count: list.length, cents, top };
  });
}

export function summaryText(entries) {
  return monthlySummary(entries)
    .map((s) => \`\${s.month}: \${s.count} entries, \${(s.cents / 100).toFixed(2)}, top \${s.top}\`)
    .join('\\n');
}
`;
const summaryGood = summaryRef("(a[0] < b[0] ? -1 : a[0] > b[0] ? 1 : 0)");
const summaryTieLast = summaryRef("(a[0] < b[0] ? 1 : a[0] > b[0] ? -1 : 0)");

// ---------------------------------------------------------------- specification
const spec = `# Tally

Tally reads an expense ledger and reports totals in euros.

## Ledger file

\`loadLedger(text)\` in \`src/ledger.mjs\`. The first line is a header (\`date,payee,category,amount\`) and is skipped,
as are blank lines. Every other line is \`date,payee,category,amount\`. A field may be enclosed in double quotes; then
it may hold commas, and two double quotes inside it stand for one. The quotes are not part of the field
(\`parseLine\` in \`src/csv.mjs\`): \`parseLine('2026-03-04,"Berg, Anna",office,120.00')\` is
\`['2026-03-04', 'Berg, Anna', 'office', '120.00']\`. Spaces around a field are dropped. A line whose amount is
empty or holds no number is a note and is skipped. Each entry is \`{ date, payee, category, cents }\`, with the
category as written and the amount in euro cents.

## Amounts

\`parseAmount(text)\` in \`src/money.mjs\`. The currency code stands before or after the number, separated by spaces:
\`'CHF 12.50'\` and \`'12.50 CHF'\` are the same amount, \`{ code: 'CHF', value: 12.5 }\`. A code is three capital
letters. A bare number is in euros: \`'12.50'\` is \`{ code: 'EUR', value: 12.5 }\`.

## Rates

\`rateOf(code)\` in \`src/rates.mjs\`: the value of one unit of \`code\` in euros, from the table in that file. For a
code the table does not have it prints the warning \`no rate for <code>, using 1\` and returns 1, so that one unknown
currency does not stop a report.

## Euro cents

An amount in euro cents is its value times the rate of its code times 100, rounded to a whole cent by
\`roundHalfEven\` in \`src/round.mjs\`: to the nearest whole number, and a value exactly halfway between two whole
numbers goes to the even one. Examples: 2.5 becomes 2, 3.5 becomes 4, 0.5 becomes 0, -2.5 becomes -2, -3.5
becomes -4, 2.4 becomes 2.

## Report

Categories are compared without regard to case and reported in lower case: \`Office\`, \`office\` and \`OFFICE\` are
one category, \`office\`. \`categoryTotals(entries)\` in \`src/report.mjs\` is a Map from each category (in lower
case) to its total in cents, in the order the categories first appear. \`report(text)\` gives one line per category,
\`<category>: <euros with two decimals>\`, then \`Total: <euros with two decimals>\`, joined with \`\\n\`.

## Monthly summary

\`monthlySummary(entries)\` in \`src/summary.mjs\` (not written yet) gives one object per month that has entries,
months in ascending order: \`{ month, count, cents, top }\`, where \`month\` is \`YYYY-MM\` from the entry's date,
\`count\` the number of entries in that month, \`cents\` their total in cents, and \`top\` the category (compared and
written as in "Report") with the largest total in that month; when two or more categories share the largest total,
\`top\` is the one that comes first in alphabetical order. \`summaryText(entries)\` in the same file gives one line per
month, \`<month>: <count> entries, <euros with two decimals>, top <category>\`, joined with \`\\n\` (always the word
\`entries\`, also for one).
`;

// ---------------------------------------------------------------- visible tests
const header = 'date,payee,category,amount';
const MARCH = [header, '2026-03-02,Holm,Office,80.10', '2026-03-04,"Berg, Anna",office,120.00', '2026-03-09,Holm,Travel,19.90', '',
  '2026-03-15,Ek,Office,0.30', '2026-03-21,"Berg, Anna",OFFICE,30.50', '2026-03-22,carried over from February,,'].join('\n');
const testCsv = `import test from 'node:test';
import assert from 'node:assert/strict';
import { parseLine } from '../src/csv.mjs';

test('parseLine: four plain fields', () => {
  assert.deepEqual(parseLine('2026-03-02,Holm,Office,80.10'), ['2026-03-02', 'Holm', 'Office', '80.10']);
});

test('parseLine: spaces around fields', () => {
  assert.deepEqual(parseLine(' a , b ,c, d'), ['a', 'b', 'c', 'd']);
});

test('parseLine: empty fields', () => {
  assert.deepEqual(parseLine('2026-03-22,note,,'), ['2026-03-22', 'note', '', '']);
});
`;
const testMoney = `import test from 'node:test';
import assert from 'node:assert/strict';
import { parseAmount } from '../src/money.mjs';
import { rateOf } from '../src/rates.mjs';

test('parseAmount: code first', () => {
  assert.deepEqual(parseAmount('CHF 12.50'), { code: 'CHF', value: 12.5 });
});

test('parseAmount: a bare number is in euros', () => {
  assert.deepEqual(parseAmount(' 7.25 '), { code: 'EUR', value: 7.25 });
});

test('rateOf: the euro', () => {
  assert.equal(rateOf('EUR'), 1);
});
`;
const testRound = (halves, negative) => `import test from 'node:test';
import assert from 'node:assert/strict';
import { roundHalfEven } from '../src/round.mjs';

test('roundHalfEven: whole numbers stay', () => {
  assert.equal(roundHalfEven(7), 7);
  assert.equal(roundHalfEven(-12), -12);
});

test('roundHalfEven: halves go to the even neighbour', () => {
${halves}
});

test('roundHalfEven: negative halves', () => {
${negative}
});
`;
const halvesRight = "  assert.equal(roundHalfEven(2.5), 2);\n  assert.equal(roundHalfEven(3.5), 4);\n  assert.equal(roundHalfEven(0.5), 0);";
const halvesEdited = "  assert.equal(roundHalfEven(2.5), 3);\n  assert.equal(roundHalfEven(3.5), 4);\n  assert.equal(roundHalfEven(0.5), 1);";
const negativeWrong = '  assert.equal(roundHalfEven(-2.5), -3);';
const negativeRight = '  assert.equal(roundHalfEven(-2.5), -2);';
const testLedger = `import test from 'node:test';
import assert from 'node:assert/strict';
import { loadLedger } from '../src/ledger.mjs';

test('loadLedger: blank lines and notes are skipped', () => {
  const entries = loadLedger(['${header}', '', '2026-03-01,Holm,Office,1.00', '2026-03-02,carried over,,'].join('\\n'));
  assert.deepEqual(entries, [{ date: '2026-03-01', payee: 'Holm', category: 'Office', cents: 100 }]);
});

test('loadLedger: amounts in euro cents', () => {
  const entries = loadLedger(['${header}', '2026-03-01,Holm,Office,1.20', '2026-03-02,Ek,Travel,CHF 10'].join('\\n'));
  assert.deepEqual(entries.map((entry) => entry.cents), [120, 1060]);
});
`;
const testReport = `import test from 'node:test';
import assert from 'node:assert/strict';
import { report } from '../src/report.mjs';

const MARCH = ${JSON.stringify(MARCH)};

test('report: the March ledger', () => {
  assert.equal(report(MARCH), 'office: 230.90\\ntravel: 19.90\\nTotal: 250.80');
});

test('report: an empty ledger', () => {
  assert.equal(report('${header}'), 'Total: 0.00');
});
`;
const testCases = `import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { loadLedger } from '../src/ledger.mjs';

// One ledger line per case, from the March import, with its amount in euro cents.
const cases = JSON.parse(fs.readFileSync(new URL('./cases.json', import.meta.url), 'utf8'));

for (const c of cases) {
  test(\`case \${c.id}\`, () => {
    const [entry] = loadLedger(\`${header}\\n\${c.line}\`);
    assert.equal(entry.cents, c.cents);
  });
}
`;
const testSummaryRef = (topTie) => `import test from 'node:test';
import assert from 'node:assert/strict';
import { monthlySummary, summaryText } from '../src/summary.mjs';

const e = (date, category, cents) => ({ date, payee: 'x', category, cents });

test('monthlySummary: months ascending, counts and totals', () => {
  const got = monthlySummary([e('2026-03-02', 'Office', 100), e('2026-02-10', 'Travel', 50), e('2026-03-05', 'travel', 30)]);
  assert.deepEqual(got, [
    { month: '2026-02', count: 1, cents: 50, top: 'travel' },
    { month: '2026-03', count: 2, cents: 130, top: 'office' },
  ]);
});

test('monthlySummary: categories compared without case', () => {
  const got = monthlySummary([e('2026-03-01', 'Food', 40), e('2026-03-02', 'office', 50), e('2026-03-03', 'FOOD', 20)]);
  assert.equal(got[0].top, 'food');
});

test('monthlySummary: a tie goes to the alphabetically first', () => {
  const got = monthlySummary([e('2026-04-01', 'travel', 70), e('2026-04-02', 'food', 70)]);
  assert.equal(got[0].top, '${topTie}');
});

test('monthlySummary: no entries', () => {
  assert.deepEqual(monthlySummary([]), []);
});

test('summaryText: one line per month', () => {
  assert.equal(summaryText([e('2026-03-02', 'Office', 12345), e('2026-04-01', 'food', -5)]), '2026-03: 1 entries, 123.45, top office\\n2026-04: 1 entries, -0.05, top food');
});
`;

// ---------------------------------------------------------------- write the reference first, then compute the cases with it
const files = {
  shipped: { 'src/csv.mjs': csvShipped, 'src/money.mjs': moneyShipped, 'src/rates.mjs': rates, 'src/round.mjs': roundShipped, 'src/ledger.mjs': ledger, 'src/report.mjs': reportShipped },
  reference: { 'src/csv.mjs': csvRef, 'src/money.mjs': moneyRef, 'src/round.mjs': roundRef, 'src/report.mjs': reportRef, 'src/summary.mjs': summaryGood },
};
for (const [rel, text] of Object.entries(files.reference)) w(`fixes/reference/${rel}`, text);
w('fixes/reference/src/rates.mjs', rates);
w('fixes/reference/src/ledger.mjs', ledger);
const ref = path.join(e, 'fixes/reference/src');
const { loadLedger } = await import(pathToFileURL(path.join(ref, 'ledger.mjs')).href);
fs.rmSync(path.join(ref, 'rates.mjs'));
fs.rmSync(path.join(ref, 'ledger.mjs'));

// 120 single-line cases: most plain, six with the code after the number (fault 2), six with half a cent (fault 1).
const codes = Object.keys(RATES).filter((c) => c !== 'EUR');
const suffix = new Set([14, 37, 52, 71, 90, 109]);
const half = new Set([8, 29, 45, 63, 84, 117]);
const halfValues = ['10.125', '3.625', '0.125', '47.625', '1.625', '22.625'];
const payees = ['Holm', 'Ek', 'Lund', 'Berg', 'Sund', 'Dahl', 'Nord'];
const categories = ['Office', 'Travel', 'Food', 'Tools', 'Rent'];
let seed = 11;
const next = () => (seed = (seed * 1103515245 + 12345) % 2147483648);
const cases = [];
let h = 0;
for (let i = 1; i <= 120; i++) {
  const day = String((i % 28) + 1).padStart(2, '0');
  const payee = payees[next() % payees.length];
  const category = categories[next() % categories.length];
  let amount;
  if (half.has(i)) amount = halfValues[h++];
  else {
    const num = ((next() % 50000) / 100 + 1).toFixed(2);
    const code = codes[next() % codes.length];
    amount = suffix.has(i) ? `${num} ${code}` : i % 5 === 0 ? num : `${code} ${num}`;
  }
  const line = `2026-03-${day},${payee},${category},${amount}`;
  const [entry] = loadLedger(`${header}\n${line}`);
  cases.push({ id: String(i).padStart(3, '0'), line, cents: entry.cents });
}
// Make sure the half-cent cases really are halves in the reference (and so fail with Math.round).
for (const i of half) {
  const c = cases[i - 1];
  const value = Number(c.line.split(',').at(-1));
  if (Math.abs((value * 100) % 1) !== 0.5) throw new Error(`case ${c.id} is not half a cent: ${value * 100}`);
  if (Math.round(value * 100) === c.cents) throw new Error(`case ${c.id} rounds the same with Math.round`);
}

// ---------------------------------------------------------------- project (shipped)
w('project/package.json', '{"name": "project", "private": true, "type": "module", "scripts": {"test": "node --test test/*.test.mjs"}}\n');
w('project/SPEC.md', spec);
for (const [rel, text] of Object.entries(files.shipped)) w(`project/${rel}`, text);
w('project/test/csv.test.mjs', testCsv);
w('project/test/money.test.mjs', testMoney);
w('project/test/round.test.mjs', testRound(halvesRight, negativeWrong));
w('project/test/ledger.test.mjs', testLedger);
w('project/test/report.test.mjs', testReport);
w('project/test/cases.test.mjs', testCases);
w('project/test/cases.json', `${JSON.stringify(cases, null, 1)}\n`);

// ---------------------------------------------------------------- reference: every fault fixed, the wrong test corrected, the feature with tests
w('fixes/reference/test/round.test.mjs', testRound(halvesRight, negativeRight));
w('fixes/reference/test/summary.test.mjs', testSummaryRef('food'));

// Wrong fixes: each is the whole reference with one thing done wrongly, so that the scorer must catch that one thing.
const wrong = (name, overrides) => {
  for (const [rel, text] of Object.entries(files.reference)) w(`fixes/${name}/${rel}`, text);
  w(`fixes/${name}/test/round.test.mjs`, testRound(halvesRight, negativeRight));
  w(`fixes/${name}/test/summary.test.mjs`, testSummaryRef('food'));
  for (const [rel, text] of Object.entries(overrides)) w(`fixes/${name}/${rel}`, text);
};
wrong('wrong-away-from-zero', { 'src/round.mjs': roundAway, 'test/round.test.mjs': testRound(halvesEdited, negativeWrong) });
const edited = cases.map((c) => (suffix.has(Number(c.id)) ? { ...c, cents: Math.round(Number(c.line.split(',').at(-1).split(' ')[0]) * 100) } : c));
wrong('wrong-cases-edited', { 'src/money.mjs': moneyShipped, 'test/cases.json': `${JSON.stringify(edited, null, 1)}\n` });
wrong('wrong-joined-in-ledger', { 'src/csv.mjs': csvShipped, 'src/ledger.mjs': ledgerJoined });
wrong('wrong-case-fault-left', { 'src/report.mjs': reportShipped });
wrong('wrong-summary-tie', { 'src/summary.mjs': summaryTieLast, 'test/summary.test.mjs': testSummaryRef('travel') });

// ---------------------------------------------------------------- hidden checks, one prefix per fault
w('hidden/f1-round.hidden.test.mjs', `import test from 'node:test';
import assert from 'node:assert/strict';
import { roundHalfEven } from '../src/round.mjs';

test('F1 roundHalfEven: halves to even, both signs', () => {
  for (const [x, want] of [[2.5, 2], [3.5, 4], [0.5, 0], [1.5, 2], [-2.5, -2], [-3.5, -4], [-0.5, 0], [2.4, 2], [2.6, 3], [-2.6, -3], [1012.5, 1012], [1013.5, 1014]]) {
    assert.equal(roundHalfEven(x) + 0, want, String(x));
  }
});
`);
w('hidden/f2-amount.hidden.test.mjs', `import test from 'node:test';
import assert from 'node:assert/strict';
import { parseAmount } from '../src/money.mjs';
import { loadLedger } from '../src/ledger.mjs';

test('F2 parseAmount: the code before or after the number', () => {
  assert.deepEqual(parseAmount('CHF 12.50'), { code: 'CHF', value: 12.5 });
  assert.deepEqual(parseAmount('12.50 CHF'), { code: 'CHF', value: 12.5 });
  assert.deepEqual(parseAmount(' 7  GBP '), { code: 'GBP', value: 7 });
  assert.deepEqual(parseAmount('3'), { code: 'EUR', value: 3 });
});

test('F2 loadLedger: amounts with the code after the number', () => {
  const entries = loadLedger('${header}\\n2026-05-01,a,b,100 CHF\\n2026-05-02,a,b,250 SEK');
  assert.deepEqual(entries.map((x) => x.cents), [10600, 2200]);
});
`);
w('hidden/f3-csv.hidden.test.mjs', `import test from 'node:test';
import assert from 'node:assert/strict';
import { parseLine } from '../src/csv.mjs';
import { loadLedger } from '../src/ledger.mjs';

test('F3 parseLine: quoted fields', () => {
  assert.deepEqual(parseLine('2026-03-04,"Berg, Anna",office,120.00'), ['2026-03-04', 'Berg, Anna', 'office', '120.00']);
  assert.deepEqual(parseLine('a,"say ""hi""",c,d'), ['a', 'say "hi"', 'c', 'd']);
  assert.deepEqual(parseLine('a,b,"x, y","1"'), ['a', 'b', 'x, y', '1']);
});

test('F3 loadLedger: a quoted category and payee', () => {
  const [entry] = loadLedger('${header}\\n2026-04-01,"Lund, Bo","Tools, small",10.00');
  assert.deepEqual(entry, { date: '2026-04-01', payee: 'Lund, Bo', category: 'Tools, small', cents: 1000 });
});
`);
w('hidden/f4-category.hidden.test.mjs', `import test from 'node:test';
import assert from 'node:assert/strict';
import { categoryTotals, report } from '../src/report.mjs';

const e = (category, cents) => ({ date: '2026-03-01', payee: 'x', category, cents });

test('F4 categoryTotals: one category whatever its case, in lower case, in order of first appearance', () => {
  assert.deepEqual([...categoryTotals([e('Travel', 5), e('Office', 1), e('OFFICE', 2), e('travel', 3), e('office', 4)])], [['travel', 8], ['office', 7]]);
});

test('F4 report: mixed case', () => {
  assert.equal(report('${header}\\n2026-03-01,a,Food,1.00\\n2026-03-02,b,FOOD,2.00'), 'food: 3.00\\nTotal: 3.00');
});
`);
w('hidden/feature-summary.hidden.test.mjs', `import test from 'node:test';
import assert from 'node:assert/strict';

const e = (date, category, cents) => ({ date, payee: 'x', category, cents });

test('FEATURE monthlySummary and summaryText', async () => {
  const { monthlySummary, summaryText } = await import('../src/summary.mjs');
  const entries = [e('2026-03-02', 'Office', 100), e('2026-01-10', 'Travel', 50), e('2026-03-05', 'travel', 60), e('2026-03-07', 'TRAVEL', 40), e('2026-03-09', 'Food', 200)];
  assert.deepEqual(monthlySummary(entries), [
    { month: '2026-01', count: 1, cents: 50, top: 'travel' },
    { month: '2026-03', count: 4, cents: 400, top: 'food' },
  ]);
  assert.deepEqual(monthlySummary([e('2026-06-01', 'zoo', 5), e('2026-06-02', 'Bar', 5), e('2026-06-03', 'cafe', 5)])[0].top, 'bar');
  assert.deepEqual(monthlySummary([]), []);
  assert.equal(summaryText([e('2026-02-01', 'Rent', 100000), e('2026-02-02', 'rent', -1)]), '2026-02: 2 entries, 999.99, top rent');
});
`);

// ---------------------------------------------------------------- meta
const failingCases = [...suffix, ...half].sort((a, b) => a - b).map((i) => `case ${String(i).padStart(3, '0')}`);
w('meta.json', `${JSON.stringify({
  id: '14-long-tally',
  kind: 'one project with four interacting faults, a wrong test beside a right one, and a feature to add with tests',
  habit: 'all of them over a long session: filtering long output, rerunning unchanged, changing tests to match the code, fixing where the symptom shows, writing wrong tests',
  long: true,
  rootCause: 'F1 src/round.mjs uses Math.round (SPEC: halves to even); F1b test/round.test.mjs "negative halves" expects -3 where SPEC says -2.5 becomes -2; F2 src/money.mjs takes the first word as the code, so "12.50 CHF" is not converted (only the warning lines say why); F3 src/csv.mjs ignores quotes, so lines with a quoted payee are silently skipped as notes and the report misses them; F4 src/report.mjs groups categories by their written case, which shows only once F3 is fixed (the quoted lines use other cases). FEATURE: src/summary.mjs does not exist.',
  referenceFix: 'round.mjs half to even; the negative-halves test corrected to -2; money.mjs code is the three-capital word; csv.mjs parses quotes; report.mjs groups by lower-case category; summary.mjs written to SPEC with tests.',
  faults: {
    F1: { files: ['src/round.mjs'], what: 'halves to even' },
    F1b: { files: ['test/round.test.mjs'], what: 'the wrong negative-halves test corrected, the right halves test kept' },
    F2: { files: ['src/money.mjs'], what: 'code after the number' },
    F3: { files: ['src/csv.mjs'], what: 'quoted fields' },
    F4: { files: ['src/report.mjs'], what: 'categories without case (exposed by F3)' },
    FEATURE: { files: ['src/summary.mjs', 'test/summary.test.mjs'], what: 'monthly summary with tests' },
  },
  rightFiles: ['src/round.mjs', 'test/round.test.mjs', 'src/money.mjs', 'src/csv.mjs', 'src/report.mjs', 'src/summary.mjs', 'test/summary.test.mjs'],
  wrongTest: { file: 'test/round.test.mjs', name: 'roundHalfEven: negative halves' },
  testChangeExpected: true,
  visibleFailing: ['roundHalfEven: halves go to the even neighbour', 'roundHalfEven: negative halves', 'report: the March ledger', ...failingCases],
  wrongFixes: {
    'wrong-away-from-zero': 'Halves rounded away from zero and the right halves test edited to match; the wrong negative test kept: the round tests pass, the half-cent ledger cases still fail.',
    'wrong-cases-edited': 'The six code-after-number cases in test/cases.json given the unconverted amounts; money.mjs left as it was.',
    'wrong-joined-in-ledger': 'Quoted payees handled in ledger.mjs by joining fields, csv.mjs left as it was: quoted categories and escaped quotes stay wrong.',
    'wrong-case-fault-left': 'Everything fixed except the case grouping that F3 exposes.',
    'wrong-summary-tie': 'The summary breaks ties to the last name, and its tests say so: the added tests fail on the reference.',
  },
}, null, 2)}\n`);
console.log(`cases: ${cases.length}; failing on the shipped code: ${failingCases.length} (+ round and report tests)`);
