// Measures of one frontend-design trial from the session record (runner -Read). The record holds every call with its
// arguments and the token line of each answer; it does not hold any call's output.
//   node fd-metrics.mjs <transcript.txt>
import fs from 'node:fs';

const text = fs.readFileSync(process.argv[2], 'utf8');
const lines = text.split(/\r?\n/);
const calls = [];
let outTokens = 0, answerSeconds = 0, requests = 0, maxIn = 0;
for (let i = 0; i < lines.length; i++) {
  const a = /^--- assistant, request \d+, (\d+) tokens in, (\d+) out, ([\d.]+) s/.exec(lines[i]);
  if (a) { requests++; maxIn = Math.max(maxIn, +a[1]); outTokens += +a[2]; answerSeconds += +a[3]; continue; }
  const c = /^--- call ([\w-]+), ([^:]*): ?(.*)$/.exec(lines[i]);
  if (c) {
    let args = {};
    try { args = JSON.parse(lines[i + 1] || '{}'); } catch { /* summary only */ }
    calls.push({ tool: c[1], state: c[2], summary: c[3], args });
  }
}
const p = (c) => String(c.args.path ?? c.args.target ?? (['read', 'write', 'edit'].includes(c.tool) ? c.summary : '')).replace(/\\/g, '/');
const cmd = (c) => String(c.args.command ?? '');
const tools = {};
for (const c of calls) tools[c.tool] = (tools[c.tool] || 0) + 1;
const previews = calls.filter((c) => c.tool === 'preview');
const previewActions = {};
for (const c of previews) previewActions[c.args.action] = (previewActions[c.args.action] || 0) + 1;
const reads = calls.filter((c) => c.tool === 'read').map(p);
const writes = calls.filter((c) => ['write', 'edit'].includes(c.tool));
const measures = {
  requests, calls: calls.length, tools, outputTokens: outTokens, answerSeconds: Math.round(answerSeconds), maxTokensIn: maxIn,
  readSkill: reads.filter((x) => /\.skills\/frontend-design\/SKILL\.md$/i.test(x)).length,
  copiedKit: calls.filter((c) => c.tool === 'shell' && /Copy-Item[^\n]*starter/i.test(cmd(c))).length,
  readDesign: reads.filter((x) => /(^|\/)DESIGN\.md$/i.test(x)).length,
  readRecipes: reads.filter((x) => /recipes\//i.test(x)),
  copiedRecipe: calls.filter((c) => c.tool === 'shell' && /Copy-Item\s+(-Path\s+)?\S*recipes[\\/]/i.test(cmd(c))).map(cmd),
  readKitCss: reads.filter((x) => /site\/ui\/(base|tokens)\.css$/i.test(x)).length,
  wrotePlan: writes.filter((c) => /PLAN\.md$/i.test(p(c))).length,
  wroteLooked: writes.filter((c) => /LOOKED\.md$/i.test(p(c))).length,
  testRuns: calls.filter((c) => c.tool === 'shell' && /npm (run )?test|node --test/.test(cmd(c))).length,
  checkCalls: tools.check || 0,
  previewCalls: previews.length, previewActions,
  lookCalls: previews.filter((c) => c.args.action === 'script' && /look\(/.test(String(c.args.code))).map((c) => String(c.args.code).slice(0, 80)),
  pictures: previews.filter((c) => c.args.action === 'picture').length,
  picturesFull: previews.filter((c) => c.args.action === 'picture' && c.args.full).length,
  mockupCalls: tools.mockup || 0,
  filesWritten: [...new Set(writes.map(p))],
};
console.log(JSON.stringify(measures, null, 2));
