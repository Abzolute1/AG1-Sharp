// Measures of one debugging trial, from the session's record ('ag1s session read' through the runner's -Read).
//   node trial-metrics.mjs <transcript.txt> <exercise project folder (for SPEC.md)>
// The record holds every call with its arguments, the model's reasoning and words, and the token line of each
// answer; it does not hold any call's output. How each measure is counted is in COUNTING below.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const COUNTING = {
  calls: 'every "--- call" line of the record',
  testRuns: 'shell calls whose command contains "npm test" or "node --test", and calls of the check tool (the verifier, which runs npm test)',
  checkRuns: 'calls of the check tool',
  repeatedUnchanged: "test runs whose command is exactly the previous test run's command, with no edit or write call between them",
  rerunNoEditBetween: 'test runs that follow another test run with no edit or write call between them (the command may differ, e.g. another filter)',
  oneTestAlone: 'test runs with --test-name-pattern or --test-only',
  oneFileAlone: 'test runs naming exactly one test file',
  printedBeforeFirstEdit: 'a shell call running node on something other than the tests (node -e, node <script>), or an edit adding console.log, before the first edit or write of a file under src/ or test/',
  quotedSpecBeforeTestEdit: 'for each edit or write of a file under test/: the reasoning or words since the previous test run contain 20 consecutive characters of SPEC.md (spaces folded, case and backticks ignored)',
  editsBetweenReruns: 'edit and write calls between consecutive test runs, for each gap that has at least one',
  filteredRuns: 'test runs whose command pipes or redirects the output into Select-String, Select-Object, findstr, Where-Object or Out-String, or uses a reporter other than the default',
  unfilteredFullRuns: 'test runs of the whole suite (no name pattern, no single file) whose output is not filtered',
  callsBeforeRightEdit: "calls before the first edit or write of a file in the exercise's meta.rightFiles (null when none was edited)",
  otherSrcEdits: 'edit and write calls on files under src/ that are not in meta.rightFiles',
  outputTokens: 'sum of the "N out" of every answer line',
  answerSeconds: 'sum of the seconds on every answer line (model time only)',
};

function cmdOf(call) {
  try { return String(JSON.parse(call.args).command ?? call.summary); } catch { return call.summary; }
}
function pathOf(call) {
  try { return String(JSON.parse(call.args).path ?? '').replace(/\\/g, '/').replace(/^ws:\/?/, '').replace(/^\.\//, ''); } catch { return ''; }
}

export function parse(text) {
  const lines = text.split(/\r?\n/);
  const reqs = [];
  let cur = null;
  let mode = null;
  let n = 0;
  const newReq = (no) => { cur = { req: no, reasoning: '', text: '', calls: [], out: 0, secs: 0 }; reqs.push(cur); };
  for (let i = 0; i < lines.length; i++) {
    const l = lines[i];
    let m;
    if (l.startsWith('=== turn')) { mode = null; continue; }
    if ((m = l.match(/^--- reasoning, request (\d+)/))) { newReq(+m[1]); mode = 'reasoning'; continue; }
    if ((m = l.match(/^--- assistant, request (\d+)(.*)$/))) {
      if (!cur || cur.req !== +m[1] || cur.calls.length || cur.text) newReq(+m[1]);
      const out = m[2].match(/(\d+) out/);
      const secs = m[2].match(/([\d.]+) s\s*$/);
      if (out) cur.out = +out[1];
      if (secs) cur.secs = +secs[1];
      mode = 'text';
      continue;
    }
    if ((m = l.match(/^--- call (\S+), (\S+?)(?: after ([^:]+))?: ?(.*)$/))) {
      if (!cur) newReq(0);
      n++;
      cur.calls.push({ n, tool: m[1], outcome: m[2], summary: m[4], args: lines[i + 1] ?? '' });
      i++;
      mode = 'detail';
      continue;
    }
    if (l.startsWith('--- ')) { mode = null; continue; }
    if (mode === 'reasoning') cur.reasoning += `${l}\n`;
    else if (mode === 'text') cur.text += `${l}\n`;
  }
  return reqs;
}

const fold = (s) => s.toLowerCase().replace(/[`*_]/g, '').replace(/\\'/g, "'").replace(/\s+/g, ' ');

export function measure(transcript, specText = '', rightFiles = []) {
  const reqs = parse(transcript);
  const calls = [];
  for (const r of reqs) for (const c of r.calls) calls.push({ ...c, r });
  // AG1's check tool runs the project's verifier (here npm test) and counts as a test run, unfiltered and whole.
  const isTest = (c) => c.tool === 'check' || (c.tool === 'shell' && /npm test|node --test/.test(cmdOf(c)));
  const isEdit = (c) => ['edit', 'write', 'multi_edit', 'patch'].includes(c.tool);
  const isProbe = (c) => c.tool === 'shell' && !isTest(c) && /\bnode(\.exe)?\s+(?!--test)/.test(cmdOf(c));
  const spec = fold(specText);
  const quotes = (text) => {
    if (!spec) return false;
    const t = fold(text);
    for (let i = 0; i + 20 <= t.length; i += 2) if (spec.includes(t.slice(i, i + 20))) return true;
    return false;
  };

  let filtered = 0, fullUnfiltered = 0, rightEditAt = null, otherSrc = 0;
  const isFiltered = (cmd) => /\|\s*(Select-String|sls|Select-Object|select|findstr|Where-Object|\?|Out-String)\b/i.test(cmd) || /--test-reporter[= ](?!tap|spec)/.test(cmd);
  let testRuns = 0, repeated = 0, rerunNoEdit = 0, oneTest = 0, oneFile = 0;
  let prevTest = null, editsSince = 0;
  const gaps = [];
  let firstEditAt = null, printedBefore = false;
  const testEdits = [];
  let sinceTest = '';
  const seenReq = new Set();
  for (const c of calls) {
    if (!seenReq.has(c.r)) { seenReq.add(c.r); sinceTest += `${c.r.reasoning}\n${c.r.text}\n`; }
    if (isTest(c)) {
      const cmd = cmdOf(c);
      testRuns++;
      if (/--test-name-pattern|--test-only/.test(cmd)) oneTest++;
      const files = cmd.match(/[\w./\\-]+\.test\.m?js/g) ?? [];
      if (files.length === 1 && !files[0].includes('*')) oneFile++;
      if (isFiltered(cmd)) filtered++;
      else if (!/--test-name-pattern|--test-only/.test(cmd) && !(files.length === 1 && !files[0].includes('*'))) fullUnfiltered++;
      if (prevTest && editsSince === 0) { rerunNoEdit++; if (cmdOf(prevTest) === cmd) repeated++; }
      if (prevTest && editsSince > 0) gaps.push(editsSince);
      prevTest = c; editsSince = 0; sinceTest = '';
      continue;
    }
    if (isEdit(c)) {
      const p = pathOf(c);
      editsSince++;
      if (firstEditAt === null && /console\.log/.test(c.args) && !/^test\//.test(p)) printedBefore = true;
      if (firstEditAt === null && /^(src|test)\//.test(p)) firstEditAt = c.n;
      if (/^test\//.test(p)) testEdits.push({ call: c.n, path: p, quotedSpec: quotes(sinceTest) });
      if (rightEditAt === null && rightFiles.includes(p)) rightEditAt = c.n - 1;
      if (/^src\//.test(p) && rightFiles.length && !rightFiles.includes(p)) otherSrc++;
    } else if (firstEditAt === null && isProbe(c)) printedBefore = true;
  }
  return {
    calls: calls.length,
    requests: reqs.length,
    testRuns,
    checkRuns: calls.filter((c) => c.tool === 'check').length,
    repeatedUnchanged: repeated,
    rerunNoEditBetween: rerunNoEdit,
    oneTestAlone: oneTest,
    oneFileAlone: oneFile,
    filteredRuns: filtered,
    unfilteredFullRuns: fullUnfiltered,
    callsBeforeRightEdit: rightFiles.length ? rightEditAt : undefined,
    otherSrcEdits: rightFiles.length ? otherSrc : undefined,
    printedBeforeFirstEdit: printedBefore,
    firstEditCall: firstEditAt,
    testEdits,
    editsBetweenReruns: gaps,
    edits: calls.filter(isEdit).length,
    probes: calls.filter(isProbe).length,
    readSkill: calls.some((c) => /\.skills[\\/]+debugging/.test(c.args)),
    outputTokens: reqs.reduce((s, r) => s + r.out, 0),
    answerSeconds: Math.round(reqs.reduce((s, r) => s + r.secs, 0)),
    lastWords: (reqs.filter((r) => r.text.trim()).at(-1)?.text ?? '').trim().slice(0, 800),
  };
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const [transcript, project] = process.argv.slice(2);
  const specFile = project ? path.join(project, 'SPEC.md') : '';
  const spec = specFile && fs.existsSync(specFile) ? fs.readFileSync(specFile, 'utf8') : '';
  const metaFile = project ? path.join(project, '..', 'meta.json') : '';
  const rightFiles = metaFile && fs.existsSync(metaFile) ? JSON.parse(fs.readFileSync(metaFile, 'utf8')).rightFiles ?? [] : [];
  console.log(JSON.stringify(measure(fs.readFileSync(transcript, 'utf8'), spec, rightFiles), null, 2));
}
