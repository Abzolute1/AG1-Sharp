---
name: strengthen-tests
description: Strengthens a JavaScript project's tests until the strength check passes, one test for each change the check says the tests did not notice.
when_to_use: When check {"kind":"strength"} fails, or says "not noticed", or a rigorous goal cannot complete because its strength receipt failed.
---

# Make the tests notice the changes

The strength check made one small change at a time in a copy of your sources and ran your tests each time. A change
the tests still passed with is "not noticed". Your job: add tests that fail with those changes.

## 1. Read the receipt

The first line is the figure, for example `strength: caught 7 of 13 changes (0.54); failed`. The bar is 0.90 of at
least 20 changes, or of every site when there are fewer. Then each change not noticed, three lines each:

```
src/price.mjs:8
  before: if (coupon === 'HALF' && sum > 100) return sum / 2;
  after:  if (coupon === 'HALF' || sum > 100) return sum / 2;
```

File and line, the line now, the line changed. Find the one difference.

## 2. For each change, write one test

Ask: which input gives a different result with `after` than with `before`? Write a test with that input which
asserts the exact result of `before`. It passes on the code and would fail with the change.

| The change | The test that catches it |
| --- | --- |
| `<` to `>=`, `>` to `<=`, `<=` to `>`, `>=` to `<` | The boundary itself, and one value on each side: `f(100)` and `f(101)`. |
| `===` to `!==`, `==` to `!=` | One input that matches and one that does not, each with its exact result. |
| `&&` to `\|\|`, `\|\|` to `&&` | An input where one side is true and the other false. |
| `+` to `-`, `-` to `+` | `assert.equal` on the exact number or string, never only truthy or `> 0`. |
| `true` to `false` | `assert.equal(x, true)`, not `assert.ok(x)`. |
| a number made one greater (`0` to `1`, `100` to `101`) | The exact value; the value at a limit; an empty list, a count, an index (off by one). |
| `if (c)` to `if (!(c))` | Both branches: one input that takes it, one that does not. A `throw` there needs `assert.throws` (`assert.rejects` for async). |

A change in a line that builds a list or a message: assert the whole list, in order, or the whole message.

Test through the real entry point too: a command-line program needs a test that runs it as a user would and checks
its output and exit code:

```js
import { spawnSync } from 'node:child_process';
const run = spawnSync(process.execPath, ['src/cli.mjs', 'add', '2', '3'], { encoding: 'utf8' });
assert.equal(run.status, 0);
assert.equal(run.stdout, '5\n');
```

Use `spawnSync` or `execFileSync`; `fork` does not work here.

## 3. Never do this

- Change the code under test so that a listed change disappears, or delete code or tests.
- Move code out of the files the check sampled, or into test or configuration files.
- Loosen an assertion, skip a test, or catch and ignore a failure.
- Write a test that only checks that something is returned.

Any edit draws a new set of changes, so fix why a kind of change is not noticed, not only the listed lines.

## 4. A change that cannot alter behaviour

Some changes do not alter what the code does (`i < n` to `i <= n` where `n` is never reached). One may stay: the
bar is 0.90, not all. Name the line and say why in one sentence when you report. If no test can tell because the
code is convoluted, make the code plainer.

## 5. Run the check again

Run `check {"kind":"test"}` first: the new tests must pass. Then `check {"kind":"strength"}`: it runs the tests
once per change within 900 s; if it stops at that limit, make the tests faster (no waits, no network), not fewer.

Rerunning it on unchanged work is not a new attempt and tells you nothing: change the tests first. After failures
on three different versions of the work the check's message offers a second way on: completing with the failed
receipt, which puts the changes not noticed to the owner to judge. Fixing them is still the better way.

A worked example: `${CLAUDE_SKILL_DIR}\example\` (the module, the weak tests, the list the check gave, the
strengthened tests).
