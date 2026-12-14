---
name: debugging
description: Finds and fixes the cause of a failing test, an error or wrong output, one hypothesis at a time.
when_to_use: When a test fails, a command errors, output does not match the specification, or a fix did not work. Also before changing a test to make it pass.
---

# Debug: find the cause, then fix it

First look, always:
- Run the project's whole test command once (in Node: `npm test`). Read its whole output: every failing test and
  every warning line.
- If those lines and the code they point at already show the cause, fix it there and go to section 6, "Finish".
- Only when the cause is still unclear after that look, or a first fix did not work, work through sections 1 to 5.
- Before you edit any test, even in an easy case, follow section 3, "Who is wrong: the code or the test".
- Never filter test output (`| Select-String`, `| Select-Object`): a filter hides the line that explains the failure.

## 1. One failing test, by name

Run the first failing test alone, by its name, and read all of its output. With Node's runner:
`node --test --test-name-pattern "words from its name" test\the-file.test.mjs`
(plain words from the name: the pattern is a regular expression, so leave out `( ) [ ] . * ? +`). This is how you
make output short: run fewer tests, never cut the output of all of them. After each change, run this test again.

If the tool says the output was cut, or shows only its head and tail: read the lines it shows, and if it says where
the whole output was kept, read that file. Do not rerun it to see the rest; run one test by name.

## 2. Read the failure

Read the first error completely: the message, `expected` and `actual`, and the first stack line in the project's own
files (`file:line`). Open that line. A later error is often a result of the first.

## 3. Who is wrong: the code or the test

- The specification decides (SPEC.md, the task, the documentation), never what the code happens to print. Find the
  sentence or example that covers this case and quote it.
- The test agrees with the specification: the code is wrong. Leave the test alone, even if a code comment
  calls the behaviour intended.
- Change a test only when it contradicts the specification. Quote that line of the specification before the edit,
  and change only the wrong expected value. Never copy the actual output into a test; never delete, skip or weaken
  a test. If the specification says nothing about the case, the test stands.

## 4. One hypothesis, checked before you edit

Write it down: "The cause is X in file:line; if so, <this value> will be <this>." Print that value before you change
anything: a print where it is made, or a small probe script (in Node: `debug-probe.mjs`, run with
`node debug-probe.mjs`; not `node -e` with quotes, which PowerShell breaks). Do not count characters, days or widths
in your head. If the value is not what you predicted, the hypothesis is wrong: write a new one.

## 5. One change at the source, then the one test again

Change the place where the wrong value is made, not where the error shows: if a test about module A fails because
module B returns a wrong value, fix B. Add no special case for the test's input. If the change did not help, undo it
before the next idea. After two wrong hypotheses, make the problem smaller: one input, one function, a print at each
place the value passes through, until you see where it first goes wrong. If a change that follows the specification
makes another test fail, keep it: there is a second fault.

## 6. Finish

- Run the project's whole test command again, unfiltered. It must pass; read its whole output, warnings too.
- Remove what you added for debugging: the prints, and probe files with a full path:
  `Remove-Item (Join-Path $PWD.ProviderPath 'debug-probe.mjs')`.
- Begin your final summary (the `complete` call's summary) with one line the owner reads first:
  `Cause: <what was wrong> in <file:line>. Fix: <what you changed>.`

## PowerShell

`tail`, `head`, `grep` and `sed` do not exist. `Remove-Item`, `Move-Item` and `Rename-Item` refuse a relative path
in the sandbox: give the full path, as in section 6, "Finish".
