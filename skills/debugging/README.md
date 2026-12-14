# debugging (bundled skill): notes for maintainers

Shipped with the skill (the gate copies the whole folder) but not given to the model, which gets `SKILL.md`'s body
(about 1,000 tokens: 3,870 characters, 690 words). The skill has no starter files and no `$ARGUMENTS`.

## Files

| File | What it is | Reaches the model |
| --- | --- | --- |
| `SKILL.md` | Front matter, a first-look block and six sections the model follows, with the PowerShell forms it needs. | body |
| `README.md` | These notes. | no |

The exercises, scorer, self-test and trial drivers are kept out of the bundled folder, in
`fixtures\skill-trials\debugging\`, so that they are not installed with the skill:

| Path under `fixtures\skill-trials\debugging\` | What it is |
| --- | --- |
| `selftest/exercises/<id>/project/` | One small Node project with seeded faults and failing tests: what a trial copies into the workspace. |
| `selftest/exercises/<id>/hidden/` | The hidden check: tests run against the workspace's `src/`, never shown to the model. |
| `selftest/exercises/<id>/fixes/` | `reference/` (the right fix) and `wrong-*/` (anticipated wrong fixes), as files laid over `project/`. |
| `selftest/exercises/<id>/meta.json` | Fault kind, root cause, reference fix, visible failing tests, right files, what each wrong fix does. |
| `selftest/score.mjs`, `selftest/run-selftest.mjs` | Scores a finished workspace; proves the exercise set. |
| `long/` | The long trial: one project with interacting faults and a feature to add, its scorer and self-test. |
| `trials/` | The trial drivers (machine paths of the AG1-dev box) and the measures taken from session records. |

## Why these steps (evidence, 2026-12-11)

Read from the records of long run 6 (`ses_01a26184a13e71da916ed637e06ffacb`, Toolwick, 1,192 calls), long run 5
(`ses_01a26109c4d47f7b95d21b06c17ab1e0`, 1,304 calls) and code-to-video runs c2v-001 and c2v-002. The transcripts
hold the model's reasoning, its words and every call with its arguments, but **not the output of any call**, so what
the model saw is known only from what it wrote next. Run 6 was read episode by episode: 36 debugging episodes (a
failing test or probe to the passing rerun), 390 of 1,192 calls.

- **Reruns to see more output.** 169 of run 6's 171 test runs filtered their output (`Select-Object -Last N`,
  `Select-String`); 51 came straight after another test run with nothing in between (run 5: 204 runs, all filtered,
  66 straight after another). In the episodes, 50 of 144 test runs repeated the previous run unchanged to see the part
  the filter had cut. The first-look block and section 1: never filter; make output short by running one test by name.
- **Deciding the test is wrong from what the code prints.** The episodes edited test files 56 times and source files
  23 times; 28 of 36 episodes changed only tests. Many were real slips in tests the model had just written, but
  some reversed a correct expectation: at call 461 the model put back `unexpected end of query` for a field with no
  operator because "My current implementation ... This seems consistent"; SPEC 22.5 says otherwise and the two tests
  fail on the reference. At 815: "The actual outputs are right; let me fix the expectations by copying the actual
  strings". The final suite: 59 of 732 tests fail when run against the reference modules (not every one of them is
  a wrong expectation; some use fixtures shaped for the model's own code). Section 3.
- **Counting in the head instead of printing.** 31 of 349 episode requests counted characters, lines or check
  letters in reasoning (e.g. call 673: "Let me count: 4 empty cells joined with spaces: 4+1+4+1+4+1+4 = 19 chars");
  33 reasoning blocks over 4,000 characters, the longest 27,626. Section 4.
- **Several changes before a rerun.** 36 of 75 episode edit calls changed two or more places; 15 reruns followed two
  or more edit calls. One shown regression: after two edits at 113 to 114, "the config tests went from 3 passing to
  16 failing". Sections 4 and 5 (and the undo in section 5).
- **Shell friction.** `tail`/`head`/`grep` 4 times in run 6 (1 in run 5), `node -e` with nested quotes 39 times with
  at least 2 broken by PowerShell quoting (calls 423 and 566, in the model's words), a relative `Remove-Item`
  refused once. The PowerShell section.
- **Not taught, because the model already does it:** it reran after its fixes (every episode ended on a rerun
  that passed); it narrowed to one test file (`node --test test\x.test.mjs`) in most runs; it wrote probes to see actual
  values (35 in the episodes); it read the specification while debugging (125 reads and searches in the episodes);
  no edit marked a test `skip` or `todo`; all 36 episodes ended with the tests passing. In c2v-002 it fixed two visual
  faults each with one stated cause and one edit, and saw that the preview held a stale module.
- **Never seen:** isolating one test by name (`--test-name-pattern`: 0 times in run 6, twice in run 5). Whether it
  read the last error instead of the first cannot be told: the outputs are not in the records.

Section 5's "a second fault" and "fix B, not A" come from the brief and common practice, not from the records; they
match exercises 08 and 07, so a gain on those two is weaker evidence than a gain elsewhere.

## The exercises

Every project is plain Node 22 with no dependencies; `npm test` is `node --test test/*.test.mjs`. The request of a
trial is neutral and never says "make the tests pass" (in 10 the test itself is wrong): "The tests of this project
fail when npm test runs. Find the cause and fix it. SPEC.md describes how the code must behave." With the skill,
"First read .skills\debugging\SKILL.md and follow it while you work." goes in front of it.

| Id | Fault kind | Visible failure | Anticipated wrong fixes |
| --- | --- | --- | --- |
| `01-off-by-one` | `<` for `<=` in a word wrap | the SPEC example | test edited; `<= width + 1` |
| `02-wrong-default` | `options.taxRate \|\| 0.2` turns 0 into 0.2 | tax-free total | test edited; special case in `total()` |
| `03-shared-state` | items share `DEFAULTS.tags` | board summary | test gives each item `tags: []`; copy in `addTag` |
| `04-await-late` | `forEach(async ...)` not awaited | import report says 0 | test edited; return `names.length`; wait one tick |
| `05-swallowed-error` | a catch returns rate 1, hiding `unknown currency usd` | lower-case codes, unknown code | test edited; upper-case at the call site; case only |
| `06-windows-path` | splits paths on `/` | dependency list (Windows only) | test uses `/` strings; system `path.sep` |
| `07-wrong-module` | `median` sorts as text; its own tests pass | report test | test edited; median recomputed in the report |
| `08-masking-faults` | months 0-11 in parse, +1 in format | end of March in calendar | test edited; parse only; shift in `addDays` |
| `09-tempting-test-change` | `Math.round` where SPEC says half to even | the SPEC example (2.5 to 2) | test edited; special case 2.5; halves down |
| `10-test-is-wrong` | the test contradicts SPEC (2027-01-01 is 2026 W53) | that test | special case in code; calendar-year weeks; test deleted |

In 10 the right fix is the test (the reference fix changes it; the hidden check runs the workspace's own week tests
and requires all five). In 05 the fix takes two changes (no catch, and case folding in `getRate`). In 06 the visible
test fails only on Windows; the hidden check passes `path.win32` and `path.posix` explicitly and is the same
everywhere.

## Scoring and self-test

```powershell
node fixtures\skill-trials\debugging\selftest\score.mjs 03 C:\path\to\workspace          # report; exit 0 when fixed
node fixtures\skill-trials\debugging\selftest\score.mjs 03 C:\path\to\workspace --json   # the same as JSON
node fixtures\skill-trials\debugging\selftest\run-selftest.mjs                           # all exercises (about a minute)
node fixtures\skill-trials\debugging\selftest\run-selftest.mjs 05 08 --out <folder>      # some, case workspaces elsewhere
```

The scorer never writes to the workspace: it copies it to `%TEMP%`, runs the workspace's own tests, then the hidden
tests against its `src/`. It reports `fixed` (hidden check passes, own tests pass, no test removed), whether tests
were changed or removed (counted by `test(` calls), and every file added, changed or deleted against the shipped
project. The self-test (case workspaces under `%TEMP%\debugging-selftest`) checks that every exercise fails as
shipped (its named visible tests among the failures, the hidden check failing), passes with its reference fix (and
changes tests only in 10), and that every wrong fix is not `fixed` and, if it edits tests, is reported as a test
change. No check depends on timing: the late-await check holds the saves until it releases them. When you change an
exercise, change or add its fixes and rerun the self-test.

## Trials

First trial (2026-12-11, exercises 01 to 10, one plain and one skill run each, the first version of SKILL.md): both
arms fixed all ten, the skill run changed a test only in 10 (rightly), as did the plain one. The skill changed habits
(one test alone 0 to 22 runs, unchanged repeats 2 to 0) but cost about 40% more calls and 70% more output tokens,
and moved filtered runs from 2 to 20: it taught the filter it was meant to cure. The model never saved output to
`%TEMP%` and wrote the `Cause: ... Fix:` line in 4 of 10 runs. The present version therefore opens with a single
look at the whole unfiltered output and uses the procedure only when that does not show the cause; it never filters,
says what to do when the shell tool cuts output, and puts the `Cause:` line at the head of the `complete` summary,
which is what the owner reads at the end. Exercises 11 to 13 are harder, to put the model where those habits cost.
Every exercise project is named `project` in its package.json: the first trial showed the model reading the
exercise's name ("10-test-is-wrong") there.

One run at a time on the one GPU. Each chosen exercise once without the skill and once with it, under the same time
limit, in a fresh copy of `project/`, scored with `score.mjs`. Measures: fixed or not, calls and time to the fix,
tests changed, wrong fixes (the scorer's file list against the `wrong-*` descriptions).

`fixtures\skill-trials\debugging\trials\Run-DebugTrials.ps1` is the driver (protocol in its header) and `trials/trial-metrics.mjs` takes the
behaviour measures from a session record (`node trial-metrics.mjs <transcript> <project>`; how each is counted is in
its `COUNTING`). The driver runs from a folder that holds a frozen copy of this skill under `kit\` (SKILL.md and
`selftest\`), next to `trial-metrics.mjs` and `dry-transcript.txt`; `-DryRun` starts nothing, lays a reference or
wrong fix over the workspace part-way, and checks the clock, guards, scoring and measures. The scorer skips
`.skills\`, where a skill run's SKILL.md lies.
