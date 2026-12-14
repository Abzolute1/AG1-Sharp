// Proves starter/test/film.test.mjs: films that must pass (of different lengths and scene counts, and with the effects
// the text checks must allow) and one film per failure kind that must fail with the right message. Not shipped to the
// model's workspace.
//
//   node fixtures\skill-trials\code-to-video\selftest\run-selftest.mjs [--out <folder>] [--skip caseName] [caseName ...]
//
// Each case gets its own workspace under <folder>\<case>\ (default: code-to-video-selftest in the system temporary
// folder, never inside the skill) holding the starter's package.json and test, the case's film, and output.txt with
// what npm test printed. Exit code 0 when every case behaved as expected.
import { spawn } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = dirname(fileURLToPath(import.meta.url));
const STARTER = join(HERE, '..', '..', '..', '..', 'skills', 'code-to-video', 'starter');

const args = process.argv.slice(2);
let casesDir = join(tmpdir(), 'code-to-video-selftest');
const only = [];
const skip = [];
let jobs = 4;
for (let i = 0; i < args.length; i++) {
  if (args[i] === '--out') casesDir = resolve(args[++i]);
  else if (args[i] === '--skip') skip.push(args[++i]);
  else if (args[i] === '--jobs') jobs = Math.max(1, Number(args[++i]) || 1);
  else only.push(args[i]);
}

const BASE = `/*TOP*/
export const meta = /*META*/{ title: 'Selftest', width: 1280, height: 720, fps: 30, duration: 30 };
export const scenes = /*SCENES*/[
  { name: 'One', start: 0, end: 7.5 },
  { name: 'Two', start: 7.5, end: 15 },
  { name: 'Three', start: 15, end: 22.5 },
  { name: 'Four', start: 22.5, end: 30 },
];
export function renderFrame(ctx, t) {
  const i = Math.max(0, scenes.findIndex((s) => t >= s.start && t < s.end));
  const s = scenes[i];
  let p = (t - s.start) / (s.end - s.start);
  /*BEFORE*/
  ctx.fillStyle = \`hsl(\${i * 40}, 40%, 12%)\`;
  ctx.fillRect(0, 0, 1280, 720);
  ctx.fillStyle = '#e8e8e8';
  ctx.font = '600 48px Segoe UI, sans-serif';
  ctx.textAlign = 'center';
  ctx.fillText(s.name, 640, 360);
  // Rows of dots above and below the name: a balanced picture, so the layout test (12) has nothing to say.
  for (const y of [140, 250, 470, 590]) {
    for (let k = 0; k < 4; k++) {
      ctx.beginPath();
      ctx.arc(200 + k * 250 + p * 100, y, 20, 0, Math.PI * 2);
      ctx.fill();
    }
  }
  /*AFTER*/
}
`;

function film(parts) {
  let src = BASE;
  for (const [key, value] of Object.entries(parts)) src = src.replace(`/*${key}*/`, value);
  return src;
}
function scenesOf(names, duration) {
  const step = duration / names.length;
  return `[${names.map((n, i) => `{ name: '${n}', start: ${i * step}, end: ${(i + 1) * step} }`).join(', ')}] || `;
}
const metaOf = (duration) => `{ title: 'Selftest', width: 1280, height: 720, fps: 30, duration: ${duration} } || `;

const cases = [
  // Films that must pass.
  { name: 'pass', film: film({}), expect: 0, messages: [/# "Selftest": 900 frames, 4 scenes/, /# scene "One" 0-7\.5 s \(frames 0-224\)/, /text "One" ~48px/] },
  { name: 'pass-short', film: film({ META: metaOf(12), SCENES: scenesOf(['One', 'Two', 'Three'], 12) }), expect: 0, messages: [/# "Selftest": 360 frames, 3 scenes/] },
  { name: 'pass-long', film: film({ META: metaOf(60), SCENES: scenesOf(['One', 'Two', 'Three', 'Four', 'Five', 'Six', 'Seven', 'Eight'], 60) }), expect: 0, messages: [/# "Selftest": 1800 frames, 8 scenes/] },
  { name: 'pass-own-module', film: film({ TOP: "import { ease } from './ease.mjs';", AFTER: 'ctx.fillRect(100 + ease(p) * 50, 650, 10, 10);' }), extra: { 'film/ease.mjs': 'export const ease = (x) => x * x * (3 - 2 * x);\n' }, expect: 0, messages: [/# "Selftest": 900 frames/] },
  { name: 'pass-typewriter', film: film({ AFTER: 'const full = "Typed one letter at a time"; const n = Math.min(full.length, Math.floor(t * 8)); if (full.slice(0, n).trim()) ctx.fillText(full.slice(0, n), 640, 620);' }), expect: 0, messages: [/text "Typed one letter at a time"/] },
  { name: 'pass-quick-slide', film: film({ AFTER: 'const q = Math.min(1, t / 0.3); ctx.fillText("Slides in", 640 * q, 150);' }), expect: 0, messages: [/text "Slides in"/] },
  { name: 'pass-highlight', film: film({ AFTER: 'ctx.fillText("Find the number", 640, 620); ctx.fillStyle = "#ffcc00"; ctx.fillText("number", 760, 620);' }), expect: 0, messages: [/text "number"/] },
  { name: 'pass-counter', film: film({ AFTER: 'ctx.fillText(`checked ${Math.floor(t * 4)} of 120`, 640, 620);' }), expect: 0, messages: [/text "checked 0 of 120"/] },
  { name: 'pass-faint-crossfade', film: film({ AFTER: 'if (i === 1) { const a = Math.min(1, Math.max(0, p * 2 - 0.5)); ctx.globalAlpha = 1 - a; ctx.fillText("Old caption here", 640, 620); ctx.globalAlpha = a; ctx.fillText("New caption here", 640, 620); ctx.globalAlpha = 1; }' }), expect: 0, messages: [/text "New caption here"/] },

  // The contract.
  { name: 'missing-film', film: null, messages: [/film\/film\.mjs does not exist yet/] },
  { name: 'syntax-error', film: 'export const meta = {;', messages: [/film\/film\.mjs could not be loaded: Unexpected token/] },
  { name: 'contract-two-scenes', film: film({ SCENES: `[{ name: 'A', start: 0, end: 15 }, { name: 'B', start: 15, end: 30 }] || ` }), messages: [/there are 2 scenes; the film needs 3 to 8/] },
  { name: 'contract-nine-scenes', film: film({ SCENES: scenesOf(['A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I'], 27), META: metaOf(27) }), messages: [/there are 9 scenes; the film needs 3 to 8/] },
  { name: 'contract-too-long', film: film({ META: metaOf(75), SCENES: scenesOf(['A', 'B', 'C'], 75) }), messages: [/meta\.duration is 75 seconds; it must be between 10 and 60/] },
  { name: 'contract-too-short', film: film({ META: metaOf(8), SCENES: scenesOf(['A', 'B', 'C'], 8) }), messages: [/meta\.duration is 8 seconds; it must be between 10 and 60/] },
  { name: 'contract-gap', film: film({ SCENES: `[{ name: 'One', start: 0, end: 7 }, { name: 'Two', start: 7.5, end: 15 }, { name: 'Three', start: 15, end: 22.5 }, { name: 'Four', start: 22.5, end: 30 }] || ` }), messages: [/scenes\[1\]\.start is 7\.5 but scenes\[0\]\.end is 7; scenes must follow each other without gaps or overlaps/] },
  { name: 'contract-meta', film: film({}).replace('fps: 30', 'fps: 24').replace('width: 1280', 'width: 1920'), messages: [/meta\.width is 1920; it must be 1280/, /meta\.fps is 24; it must be 30/] },
  { name: 'node-import', film: film({ TOP: "import { readFileSync } from 'node:fs';" }), messages: [/film\/film\.mjs imports "node:fs"; the film runs in a browser/] },
  { name: 'url-import', film: film({ TOP: "import confetti from 'https://example.invalid/confetti.mjs';" }), messages: [/film\/film\.mjs imports "https:\/\/example\.invalid\/confetti\.mjs"/] },

  // Valid Canvas 2D calls.
  { name: 'throws', film: film({ BEFORE: 'if (t > 13.3 && t < 13.4) throw new Error("boom");' }), messages: [/frame 400 \(t=13\.333 s, scene "Two"\) threw: Error: boom/] },
  { name: 'nan-argument', film: film({ AFTER: 'if (i === 2) { ctx.beginPath(); ctx.moveTo(undefined * 2, 10); ctx.lineTo(5, 5); ctx.stroke(); }' }), messages: [/frame 450 \(t=15 s, scene "Three"\): call #\d+ moveTo\(NaN, 10\): argument 1 is NaN; a browser silently skips this call/] },
  { name: 'nan-colour', film: film({ AFTER: 'ctx.fillStyle = `rgba(255, 255, 255, ${p / (i - 3)})`; if (i === 3 && p === 0) { ctx.fillRect(0, 0, 10, 10); }' }), messages: [/frame 675 \(t=22\.5 s, scene "Four"\): call #\d+ fillStyle = "rgba\(255, 255, 255, NaN\)": the colour contains "nan"/] },
  { name: 'negative-radius', film: film({ AFTER: 'ctx.beginPath(); ctx.arc(100, 100, 10 - p * 20, 0, 1); ctx.fill();' }), messages: [/threw: arc\(100, 100, -[\d.]+, 0, 1\): the radius -[\d.]+ is negative \(a browser throws IndexSizeError\)/] },
  { name: 'bad-font', film: film({ AFTER: 'ctx.font = "bold Segoe UI 40px"; ctx.fillText("x", 640, 200);' }), messages: [/font = "bold Segoe UI 40px": the font is not a CSS font shorthand the browser can parse/] },
  { name: 'alpha-overshoot', film: film({ AFTER: 'ctx.globalAlpha = 1 + 0.1 * Math.sin(p * Math.PI);' }), messages: [/call #\d+ globalAlpha = 1\.\d+: globalAlpha 1\.\d+ is outside 0 to 1; a browser ignores the assignment \(clamp it\)/] },
  { name: 'invalid-colour', film: film({ AFTER: 'ctx.strokeStyle = "grey50";' }), messages: [/strokeStyle = "grey50": the colour is not a CSS colour the browser can parse/] },
  { name: 'gradient-stop', film: film({ AFTER: 'const g = ctx.createLinearGradient(0, 0, 10, 0); g.addColorStop(1.2, "#fff");' }), messages: [/threw: linearGradient#1\.addColorStop\(1\.2, "#fff"\): the offset 1\.2 is outside 0 to 1 \(a browser throws IndexSizeError\)/] },
  { name: 'async-frame', film: film({}).replace('export function renderFrame', 'export async function renderFrame'), messages: [/threw: renderFrame returned a Promise; it must draw synchronously/] },
  { name: 'unbalanced-save', film: film({ AFTER: 'ctx.save(); ctx.save(); ctx.restore();' }), messages: [/frame 0 \(t=0 s, scene "One"\) ends with 1 save\(\) not matched by restore\(\)/] },
  { name: 'unknown-api', film: film({ AFTER: 'ctx.drawImage({}, 0, 0);' }), messages: [/frame 0 \(t=0 s, scene "One"\) threw: drawImage\(object, 0, 0\): drawImage\(\) is not available/] },
  { name: 'empty-text', film: film({ AFTER: 'if (i === 1) ctx.fillText("", 640, 200);' }), messages: [/frame 225 \(t=7\.5 s, scene "Two"\): call #\d+ fillText\("", 640, 200\): draws an empty string/] },
  { name: 'text-off-canvas', film: film({ AFTER: 'if (i === 0) ctx.fillText("Gone", 640 + 2000 * (1 - p), 200);' }), messages: [/frame 0 \(t=0 s, scene "One"\): call #\d+ fillText\("Gone", 2640, 200\): the text lies fully outside the 1280x720 canvas \(its box on the canvas is x 2583\.523 to 2696\.477, y 161\.6 to 209\.6, after the current transform\)/] },
  { name: 'text-off-canvas-transformed', film: film({ AFTER: 'if (i === 0) { ctx.save(); ctx.translate(0, -400); ctx.fillText("Up", 640, 300); ctx.restore(); }' }), messages: [/call #\d+ fillText\("Up", 640, 300\): the text lies fully outside the 1280x720 canvas \(its box on the canvas is x [\d.]+ to [\d.]+, y -138\.4 to -90\.4/] },

  // A complete picture that moves and changes.
  { name: 'too-few-draws', film: film({ BEFORE: 'if (i === 1) { ctx.fillStyle = "#000"; ctx.fillRect(0, 0, 1280, 720); ctx.fillStyle = "#fff"; ctx.fillRect(10, 10, 5, 5); return; }' }), messages: [/225 frames draw fewer than 5 things/, /frame 225 \(t=7\.5 s, scene "Two"\) makes 2 drawing calls/] },
  { name: 'static-scene', film: film({ BEFORE: 'if (i === 2) p = 0.5;' }), messages: [/scene "Three" \(frames 450 to 674\): all 225 frames are identical; nothing moves/] },
  { name: 'same-as-neighbour', film: film({ BEFORE: 'const shown = i === 2 ? 1 : i;' }).replace('hsl(${i * 40}', 'hsl(${shown * 40}').replace('ctx.fillText(s.name', 'ctx.fillText(scenes[shown].name'), messages: [/scene "Three" starts \(frame 450\) exactly as scene "Two" starts \(frame 225\); a new scene must change the picture/] },

  // A pure function of t.
  { name: 'impure-state', film: film({ TOP: 'let calls = 0;', AFTER: 'calls += 1; ctx.fillRect(calls % 7, 0, 1, 1);' }), messages: [/frame \d+ \(t=[\d.]+ s, scene "\w+"\) draws a different call sequence when rendered again after frame \d+: call #\d+ was fillRect\(\d, 0, 1, 1\) after frame \d+ but fillRect\(\d, 0, 1, 1\) after frame \d+/] },
  { name: 'math-random', film: film({ AFTER: 'ctx.fillRect(Math.random() * 10, 0, 1, 1);' }), messages: [/frame 0 \(t=0 s, scene "One"\) threw: Math\.random\(\) was called; the film must be a pure function of t/] },
  { name: 'math-random-at-load', film: film({ TOP: 'const stars = Array.from({ length: 5 }, () => Math.random());' }), messages: [/Math\.random\(\) was called while film\/film\.mjs \(or a module it imports\) was loading/] },
  { name: 'date-now', film: film({ AFTER: 'if (i === 3) ctx.fillRect(Date.now() % 5, 0, 1, 1);' }), messages: [/frame 675 \(t=22\.5 s, scene "Four"\) threw: Date\.now\(\) was called/] },
  { name: 'performance-now', film: film({ AFTER: 'if (i === 3) ctx.fillRect(performance.now() % 5, 0, 1, 1);' }), messages: [/frame 675 \(t=22\.5 s, scene "Four"\) threw: performance\.now\(\) was called/] },
  { name: 'timer', film: film({ AFTER: 'if (i === 1) setTimeout(() => {}, 10);' }), messages: [/frame 225 \(t=7\.5 s, scene "Two"\) threw: a timer \(setTimeout\) was started/] },
  { name: 'timer-at-load', film: film({ TOP: 'setInterval(() => {}, 1000);' }), messages: [/could not be loaded: a timer \(setInterval\) was started; .* while film\/film\.mjs \(or a module it imports\) was loading/] },
  { name: 'network', film: film({ AFTER: 'if (i === 2) fetch("http://127.0.0.1:9/x");' }), messages: [/frame 450 \(t=15 s, scene "Three"\) threw: fetch\(\) was called; the film may not use the network/] },

  // Fast enough: a frame that takes 110 ms (a synchronous wait, since the clocks are not available to the film).
  { name: 'slow', film: film({ META: metaOf(10), SCENES: scenesOf(['A', 'B', 'C'], 10), AFTER: 'Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 110);' }), messages: [/6\. the whole film runs through the recorder within its time budget/, /the 300 frames took [\d.]+ s; the budget is 30 s/] },

  // Text a viewer reads.
  { name: 'safe-area', film: film({ AFTER: 'if (i === 1) ctx.fillText("Edge label", 120, 40);' }), messages: [/text "Edge label" is outside the safe area from frame 225 \(t=7\.5 s, scene "Two"\) for 225 frames/] },
  { name: 'slow-slide', film: film({ AFTER: 'const q = Math.min(1, t / 3); ctx.fillText("Slides in slowly", 640 * q, 150);' }), messages: [/text "Slides in slowly" is outside the safe area from frame 0/] },
  { name: 'too-brief', film: film({ AFTER: 'if (t >= 3 && t < 3.5) ctx.fillText("Blink and miss it", 640, 620);' }), messages: [/text "Blink and miss it" \(4 words\) is readable for at most 15 frames \(0\.5 s, from frame 90 \(t=3 s, scene "One"\)\); it needs 34 frames/] },
  { name: 'too-brief-long-sentence', film: film({ AFTER: 'if (t >= 3 && t < 5) ctx.fillText("A sentence of nine words needs three whole seconds", 640, 620);' }), messages: [/\(9 words\) is readable for at most 60 frames \(2 s, .*it needs 77 frames/] },
  { name: 'faint-too-brief', film: film({ AFTER: 'if (t >= 3 && t < 6) { ctx.globalAlpha = t < 5.6 ? 0.3 : 1; ctx.fillText("Mostly faint words", 640, 620); ctx.globalAlpha = 1; }' }), messages: [/text "Mostly faint words" \(3 words\) is readable for at most 12 frames/] },
  { name: 'flashing', film: film({ AFTER: 'if (i === 2 && Math.floor(t * 10) % 2 === 0) ctx.fillText("Flash", 640, 620);' }), messages: [/text "Flash" appears 4 times between frame 450 \(t=15 s, scene "Three"\) and frame \d+/] },
  { name: 'overlap', film: film({ AFTER: 'if (i === 0) { ctx.fillText("Left words", 640, 200); ctx.fillText("Right words", 660, 210); }' }), messages: [/from frame 0 \(t=0 s, scene "One"\): text "Left words" \(box x \d+-\d+, y \d+-\d+\) and text "Right words" \(box x \d+-\d+, y \d+-\d+\) cover each other/] },
  // What the frame shows: text under an opaque rectangle or outside the clip is not seen (the kit's transitions rely on it).
  { name: 'pass-covered-text', film: film({ AFTER: 'if (i === 0) { ctx.fillText("Under words", 640, 200); ctx.fillStyle = "#101010"; ctx.fillRect(0, 0, 1280, 720); ctx.fillStyle = "#e8e8e8"; ctx.fillText("Over words", 650, 205); for (let k = 0; k < 4; k++) for (const y of [290, 390, 490]) ctx.fillRect(500 + k * 80, y, 40, 30); }' }), expect: 0, messages: [/text "Over words"/] },
  { name: 'pass-clipped-away', film: film({ AFTER: 'if (i === 0) { ctx.save(); ctx.beginPath(); ctx.rect(0, 0, 100, 100); ctx.clip(); ctx.fillText("Hidden words", 650, 365); ctx.restore(); }' }), expect: 0, messages: [/# "Selftest": 900 frames/] },
  { name: 'clip-restored', film: film({ AFTER: 'if (i === 0) { ctx.save(); ctx.beginPath(); ctx.rect(0, 0, 100, 100); ctx.clip(); ctx.restore(); ctx.fillText("Shown words", 650, 365); }' }), messages: [/text "One" \(box [^)]*\) and text "Shown words" \(box [^)]*\) cover each other|text "Shown words" \(box [^)]*\) and text "One" \(box [^)]*\) cover each other/] },
  { name: 'import-outside-film', film: film({ TOP: "import '../player.mjs';" }), messages: [/film\/film\.mjs imports "\.\.\/player\.mjs"; .*nothing outside film\//] },

  // The kit's reading time agrees with test 8: a text shown exactly readSeconds() passes, one frame less fails.
  { name: 'read-time-exact', kit: true, film: film({ TOP: "import { readSeconds } from './kit/index.mjs'; const S = 'Eight words make a sentence of this length'; const N = Math.ceil(readSeconds(S) * 30);", AFTER: 'const f = Math.round(t * 30); if (f >= 90 && f < 90 + N) ctx.fillText(S, 640, 620);' }), expect: 0, messages: [/text "Eight words make a sentence of this length"/] },
  { name: 'read-time-one-short', kit: true, film: film({ TOP: "import { readSeconds } from './kit/index.mjs'; const S = 'Eight words make a sentence of this length'; const N = Math.ceil(readSeconds(S) * 30) - 1;", AFTER: 'const f = Math.round(t * 30); if (f >= 90 && f < 90 + N) ctx.fillText(S, 640, 620);' }), messages: [/\(8 words\) is readable for at most 68 frames .* it needs 69 frames/] },

  // Every recipe is a film that passes, built only from the kit.
  { name: 'recipe-title', recipe: 'title.mjs', expect: 0, messages: [/# pass 15/] },
  { name: 'recipe-explainer', recipe: 'explainer.mjs', expect: 0, messages: [/# pass 15/, /# steps: 3 states in scene "Search"/] },
  { name: 'recipe-diagram', recipe: 'diagram.mjs', expect: 0, messages: [/# pass 15/] },
  { name: 'recipe-data', recipe: 'data.mjs', expect: 0, messages: [/# pass 15/] },

  // Steps: the three faults of film c2v-003 (binary search) and a wrong count, seeded into the explainer recipe.
  // c2v-003 never showed its third check: the film draws its own headings and stops before the last state.
  { name: 'steps-state-never-shown', recipe: 'explainer.mjs', patch: [['  track.draw(ctx, t, { pal });', "  { const j = Math.min(track.at(t).i, track.count - 2); badge(ctx, `Check ${j + 1} of ${track.count}`, W / 2, SAFE.y + 20, { color: pal.accent2 }); text(ctx, track.headings[j], W / 2, SAFE.y + 84, { role: 'heading', color: pal.text }); text(ctx, track.captions[j], W / 2, 600, { role: 'body', color: pal.text }); }"]],
    messages: [/not ok 11 /, /state 3 of 3 \("Check 3 of 3" \/ "Middle of 5 to 6: index 5" \/ "23 = 23: found at index 5"\) is never on screen in scene "Search"/] },
  // c2v-003 moved lo and hi before the comparison that moves them: here the pointers run one state ahead.
  { name: 'steps-pointers-ahead', recipe: 'explainer.mjs', patch: [['pointers: track.pointers(t),', 'pointers: track.pointers(Math.min(track.duration, t + track.slots[0].dur)),']],
    messages: [/not ok 11 /, /state 1 of 3 \([^)]*\): at frame \d+ the label "(lo|hi|mid)" is at x \d+; this state puts it at x \d+/] },
  // c2v-003 kept "Step 2" over the found cell: here the second check's label stays on screen in the third.
  { name: 'steps-stale-text', recipe: 'explainer.mjs', patch: [['  track.draw(ctx, t, { pal });', "  track.draw(ctx, t, { pal });\n  if (track.at(t).last) badge(ctx, `Check ${track.count - 1} of ${track.count}`, W / 2, 540, { color: pal.accent2 });"]],
    messages: [/not ok 11 /, /state 3 of 3 \([^)]*\) holds the screen from frame \d+, but at frame \d+ the text "Check 2 of 3" of state 2 is still on screen/] },
  // c2v-003 said "found in 3 checks" over two: here the recap counts one check less than the list has.
  { name: 'steps-wrong-count', recipe: 'explainer.mjs', patch: [['in ${track.count} checks`;', 'in ${track.count - 1} checks`;']],
    messages: [/not ok 11 /, /text "Found 23 at index 5 in 2 checks" \(from frame \d+\) counts 2, but the steps list has 3 states/] },
  { name: 'steps-not-a-list', film: film({ TOP: 'export const steps = { states: [] };' }), messages: [/the export `steps` is not a list of states with their texts/] },

  // c2v-006 frame 1030: the recap's heading set by hand 3 px above its first line (and the list off to one side).
  { name: 'recap-heading-on-list', recipe: 'explainer.mjs', patch: [["  headingLines(ctx, RECAP_HEAD, RECAP, { numbered: true, pal, appear: (t - 0.1) / 0.4 });", "  text(ctx, RECAP_HEAD, W / 2, 370, { role: 'heading', color: pal.text });\n  RECAP.forEach((line, i) => text(ctx, `${i + 1}.  ${line}`, 400, 410 + i * 50, { role: 'body', color: pal.text, align: 'left' }));"]],
    messages: [/not ok 10 /, /text "Found 23 at index 5 in 3 checks" \(box [^)]*\) and text "1\.  Look at the middle number" \(box [^)]*\) are 3 px apart, one above the other; they need 6 px/] },
  { name: 'pass-recap-under-cells', recipe: 'explainer.mjs', patch: [["  headingLines(ctx, RECAP_HEAD, RECAP, { numbered: true, pal, appear: (t - 0.1) / 0.4 });", "  cells(ctx, { x: SAFE.x, y: 110, w: SAFE.w, h: 150 }, VALUES, { pal });\n  headingLines(ctx, RECAP_HEAD, RECAP, { pal, within: { x: 0, y: 270, w: W, h: 400 }, appear: (t - 0.1) / 0.4 });"]], expect: 0, messages: [/# pass 15/] },

  // Figures: a chart value without an origin fails, naming the bar.
  { name: 'figure-bare-number', recipe: 'data.mjs', patch: [["{ label: 'Wait', value: example(9) }", "{ label: 'Wait', value: 9 }"]],
    messages: [/could not be loaded: DATA value "Wait" is the bare number 9: a number shown as a fact must say where it comes from/] },
  { name: 'figure-bare-in-chart', kit: true, film: film({ TOP: "import { barChart, countUp, given } from './kit/index.mjs';", AFTER: "if (i === 2) barChart(ctx, { x: 300, y: 200, w: 680, h: 300 }, [{ label: 'A', value: given(3, 'test') }, { label: 'B', value: 7 }]); if (i === 3) countUp(ctx, 0, 42, p, 640, 620);" }),
    messages: [/frame 450 \(t=15 s, scene "Three"\) threw: Error: barChart value 2 \("B"\) is the bare number 7/, /frame 675 \(t=22\.5 s, scene "Four"\) threw: Error: countUp is the bare number 42/] },

  // The look, measured: for each check a wrong and a right example.
  { name: 'layout-off-centre', film: film({ AFTER: 'if (i === 1) { ctx.fillStyle = "#151520"; ctx.fillRect(0, 0, 1280, 720); ctx.fillStyle = "#e8e8e8"; ctx.fillText("Up high", 640, 120); for (let k = 0; k < 5; k++) ctx.fillRect(300 + k * 140, 160 + p * 4, 100, 60); }' }),
    messages: [/not ok 12 /, /scene "Two"\) to frame \d+: the content \(y 8\d-2\d\d\) has its middle at y 1\d\d, \d+ px above the frame's middle/] },
  { name: 'layout-band', film: film({ AFTER: 'if (i === 1) { ctx.fillStyle = "#151520"; ctx.fillRect(0, 0, 1280, 720); ctx.fillStyle = "#e8e8e8"; ctx.fillText("A heading", 640, 140); for (let k = 0; k < 5; k++) ctx.fillRect(300 + k * 140, 520 + p * 4, 100, 60); }' }),
    messages: [/not ok 12 /, /scene "Two"\) to frame \d+: nothing is drawn from y 1\d\d to 52\d \(\d+ px, \d+ % of the height\)/] },
  { name: 'pass-layout-column', film: film({ AFTER: 'if (i === 1) { ctx.fillStyle = "#151520"; ctx.fillRect(0, 0, 1280, 720); ctx.fillStyle = "#e8e8e8"; ctx.fillText("A heading", 640, 300); for (let k = 0; k < 5; k++) ctx.fillRect(300 + k * 140, 330 + p * 4, 100, 60); ctx.fillText("A caption", 640, 450); }' }), expect: 0, messages: [/# pass 15/] },
  { name: 'contrast-low', film: film({ AFTER: 'ctx.fillStyle = "#3a3a3a"; ctx.fillText("Dim grey words", 640, 650);' }),
    messages: [/not ok 13 /, /text "Dim grey words" has a contrast of 1\.\d+:1 against what is behind it; it needs 3:1/] },
  { name: 'pass-faded-on-purpose', film: film({ AFTER: 'ctx.globalAlpha = 0.6; ctx.fillStyle = "#e8e8e8"; ctx.fillText("Faded on purpose", 640, 650); ctx.globalAlpha = 1;' }), expect: 0, messages: [/# pass 15/] },
  { name: 'shape-over-text', film: film({ AFTER: 'ctx.fillText("Tinted label", 640, 650); ctx.fillStyle = "rgba(255, 160, 0, 0.12)"; ctx.fillRect(440, 600, 400, 64);' }),
    messages: [/not ok 13 /, /text "Tinted label" has a shape filled over it after it was drawn \(opacity 0\.12\), which tints it/] },
  { name: 'pass-panel-under-text', film: film({ AFTER: 'ctx.fillStyle = "rgba(255, 160, 0, 0.12)"; ctx.fillRect(440, 600, 400, 64); ctx.fillStyle = "#e8e8e8"; ctx.fillText("Label on a panel", 640, 650);' }), expect: 0, messages: [/# pass 15/] },
  { name: 'caption-repeats', film: film({ AFTER: 'ctx.font = "400 30px Segoe UI, sans-serif"; ctx.fillText("Parse", 400, 655); ctx.fillText("120 ms", 880, 655); ctx.fillText("Parse: 120 ms", 640, 540);' }),
    messages: [/not ok 14 /, /the caption "Parse: 120 ms" only repeats words already on screen/] },
  { name: 'pass-caption-adds', film: film({ AFTER: 'ctx.font = "400 30px Segoe UI, sans-serif"; ctx.fillText("Parse", 400, 655); ctx.fillText("120 ms", 880, 655); ctx.fillText("Parse reads the source: 120 ms", 640, 540);' }), expect: 0, messages: [/# pass 15/] },

  // 3D films (film/kit/3d.mjs, test/film3d.test.mjs): the two 3D recipes pass; for each 3D check a wrong and a right example.
  { name: 'recipe-assembly3d', recipe: 'assembly3d.mjs', expect: 0, messages: [/# pass 24/, /# 3D stage: 12 parts/] },
  { name: 'recipe-object3d', recipe: 'object3d.mjs', expect: 0, messages: [/# pass 24/, /# 3D stage: 5 parts/] },
  { name: '3d-camera-under-floor', recipe: 'object3d.mjs', patch: [['pitch: 20, fit: 0.56', 'pitch: -14, fit: 0.56']], messages: [/not ok 17 /, /frame 0 \(t=0 s, scene "Title"\) to frame 689: the camera is under the floor \(its height is -0\.\d+ m\); raise its pitch or target/] },
  { name: '3d-subject-cut-off', recipe: 'object3d.mjs', patch: [['pitch: 20, fit: 0.56', 'pitch: 20, fit: 1.4']], messages: [/not ok 18 /, /part "body" is cut off by the frame \(\d+ px past the top edge[^)]*\); no shot covers this time, so the whole subject must be in frame/] },
  { name: '3d-close-up-without-shot', recipe: 'assembly3d.mjs', patch: [["    { from: AT.inside, to: AT.doors + 1.4, show: ['shelf', 'rail'] },   // the close-up on the inside\n", '']], messages: [/not ok 18 /, /frame 450 \(t=15 s, scene "Inside"\) to frame 6\d\d: part "plinth" is cut off by the frame \(\d+ px past the bottom edge\); no shot covers this time/] },
  { name: '3d-through-floor', recipe: 'object3d.mjs', patch: [['at: [0, y + s.size[1] / 2, 0]', 'at: [0, y + s.size[1] / 2 - 0.01, 0]']], messages: [/not ok 19 /, /part "base" reaches 10 mm below the floor \(y = 0\); raise it/] },
  { name: '3d-parts-overlap', recipe: 'object3d.mjs', patch: [['y += s.size[1];', 'y += s.size[1] * 0.8;']], messages: [/not ok 19 /, /parts "body" and "light ring" pass 30 mm into each other; parts may touch, not overlap/] },
  { name: '3d-labels-on-each-other', recipe: 'object3d.mjs', patch: [["side: 'right', from: AT.turn + 0.8", "pin: [980, 300], from: AT.turn + 0.8"], ["side: 'left', from: AT.turn + 1.4", "pin: [1000, 310], from: AT.turn + 1.4"]], messages: [/not ok 20 /, /labels "Light ring" and "Soft-touch body" overlap; give them different times, or let the kit place them \(no pin\)/] },
  { name: '3d-label-outside-safe-area', recipe: 'object3d.mjs', patch: [["side: 'right', from: AT.turn + 0.8", "pin: [1230, 300], from: AT.turn + 0.8"]], messages: [/not ok 20 /, /label "Light ring" \(box x 1155-1305, y \d+-\d+\) is outside the safe area \(48 px from every edge\)/] },
  { name: '3d-assembly-unfinished', recipe: 'object3d.mjs', patch: [['assemble(NAMES, 2.9,', 'assemble(NAMES, END - 1,']], messages: [/not ok 21 /, /the assembly of "base", "body", "light ring", "top plate", "button" ends at [\d.]+ s, after the film's last frame/] },
  { name: '3d-camera-jump', recipe: 'object3d.mjs', patch: [['lookAt(BACK, 1.6, AIM),', 'lookAt(BACK, 0.02, AIM),']], messages: [/not ok 22 /, /frame 478 \(t=15\.933 s, scene "Exploded"\): the camera moves 0\.\d+ m \(\d+ % of its distance\) in one frame with no cut; ease the move over more time, or make it a cut\(15\.933/] },
  { name: '3d-pass-declared-cut', recipe: 'object3d.mjs', patch: [['orbit, dolly, lookAt,', 'orbit, dolly, lookAt, cut,'], ['    dolly(BACK, 1.6, { fit: 0.56 }),\n    lookAt(BACK, 1.6, AIM),', '    cut(BACK + 0.8, { target: AIM, fit: 0.56 }),']], expect: 0, messages: [/# pass 24/, /1 cuts/] },
  { name: '3d-impure-motion', recipe: 'object3d.mjs', patch: [['orbit, dolly, lookAt,', 'orbit, dolly, lookAt, motion,'], ['const S = stage3d({', 'let calls = 0;\nconst S = stage3d({'], ['  moves: [\n', "  moves: [\n    motion('button', AT.turn + 2, 2, () => ({ offset: [0, 0.002 * (calls++ % 3), 0] })),\n"]], messages: [/not ok 23 /, /the scene is not a pure function of t \(a motion\(\) function that keeps state, or a stage changed while the film runs\)/] },

  // The films made so far (skipped where their folders are not on this machine). What the new checks (11 to 14)
  // find in them, and the frames read as clean by eye, which they must not report.
  { name: 'earlier-c2v-001', filmDir: 'C:\\AG1-dev-workspaces\\c2v-001\\film', messages: [/# pass 13/, /not ok 12 /, /not ok 13 /, /text "login\.ts" has a contrast of 4\.07:1/] },
  { name: 'earlier-c2v-002', filmDir: 'C:\\AG1-dev-workspaces\\c2v-002\\film', expect: 0, messages: [/# pass 15/] },
  // c2v-003: held off-centre in "The row" before its caption, after the pointers moved early (frame 521), and in
  // the recap (frame 821). Read clean: 101 and 421.
  { name: 'earlier-c2v-003', filmDir: 'C:\\AG1-dev-workspaces\\c2v-003\\film', cleanFrames: [101, 421],
    messages: [/# pass 14/, /not ok 12 /, /frame 131 \(t=4\.367 s, scene "The row"\) to frame 205: the content \(y 64-443\)/, /frame 476 \([^)]*"Check 2 and found"\) to frame 526: the content/, /frame 727 \([^)]*"Recap"\) to frame 839: the content \(y 210-641\) has its middle at y 425, 65 px below/], absent: [/not ok 13 /, /not ok 14 /] },
  // c2v-004: the empty band over both diagram scenes (frames 221, 381, 511), a tint drawn over the active step's
  // label (381, 511), and captions that only repeat the box and the badge (381, 511). Read clean: 61 and 701.
  { name: 'earlier-c2v-004', filmDir: 'C:\\AG1-dev-workspaces\\c2v-004\\film', cleanFrames: [61, 701],
    messages: [/# pass 12/, /scene "The route"\) to frame 284: nothing is drawn from y 116 to 301/, /scene "Each step's time"\) to frame 614: nothing is drawn from y 116 to 297/,
      /text "TCP \+ TLS" has a shape filled over it/, /text "Render page" has a shape filled over it/, /the caption "2\. TCP \+ TLS: 120 ms" only repeats words already on screen/, /the caption "4\. Render page: 950 ms" only repeats/] },
  // c2v-005 and c2v-006 (skill 367142bd, trace and stepTrack): read correct by hand. c2v-006's recap heading sits
  // 3 px over its first line (frame 1030); its partition frames read clean.
  { name: 'earlier-c2v-005', filmDir: 'C:\\AG1-dev-workspaces\\c2v-005\\film', expect: 0, messages: [/# pass 15/, /# steps: 3 states in scene "Search"/] },
  { name: 'earlier-c2v-006', filmDir: 'C:\\AG1-dev-workspaces\\c2v-006\\film', cleanFrames: [200, 290, 455, 625, 710, 800],
    messages: [/# pass 14/, /# steps: 7 states in scene "Partition"/, /frame 889 \(t=29\.633 s, scene "Recap"\): text "Example: pivot 5 lands at index 2" \(box [^)]*\) and text "1\. Left of the pivot: all smaller" \(box [^)]*\) are 3 px apart/] },
  { name: 'earlier-reference', filmDir: [join(HERE, '..', '..', '..', '..', 'artifacts', 'code-to-video', 'reference-opus', 'film'), join(process.env.USERPROFILE ?? '', 'Documents', 'AG1-dev', 'artifacts', 'code-to-video', 'reference-opus', 'film')].find(existsSync) ?? 'missing', expect: 0, messages: [/# pass 15/] },
];
function runCase(c) {
  const dir = join(casesDir, c.name);
  rmSync(dir, { recursive: true, force: true });
  mkdirSync(join(dir, 'test'), { recursive: true });
  cpSync(join(STARTER, 'package.json'), join(dir, 'package.json'));
  for (const f of ['film.test.mjs', 'film3d.test.mjs']) cpSync(join(STARTER, 'test', f), join(dir, 'test', f));
  if (c.filmDir) {
    if (!existsSync(c.filmDir)) return Promise.resolve({ name: c.name, ok: true, skipped: true, problems: [], seconds: 0 });
    cpSync(c.filmDir, join(dir, 'film'), { recursive: true });
  } else if (c.recipe) {
    cpSync(join(STARTER, 'film', 'kit'), join(dir, 'film', 'kit'), { recursive: true });
    cpSync(join(STARTER, 'recipes', c.recipe), join(dir, 'film', 'film.mjs'));
    // A recipe with a fault seeded in: each [from, to] must be found, or the case is broken, not passed.
    if (c.patch) {
      let src = readFileSync(join(dir, 'film', 'film.mjs'), 'utf8');
      for (const [from, to] of c.patch) {
        if (!src.includes(from)) return Promise.resolve({ name: c.name, ok: false, problems: [`the recipe no longer contains ${JSON.stringify(from)}`], seconds: 0 });
        src = src.replace(from, to);
      }
      writeFileSync(join(dir, 'film', 'film.mjs'), src);
    }
  } else if (c.film !== null) {
    mkdirSync(join(dir, 'film'), { recursive: true });
    writeFileSync(join(dir, 'film', 'film.mjs'), c.film);
    if (c.kit) cpSync(join(STARTER, 'film', 'kit'), join(dir, 'film', 'kit'), { recursive: true });
  }
  for (const [path, text] of Object.entries(c.extra || {})) writeFileSync(join(dir, path), text);
  const started = Date.now();
  return new Promise((resolveCase) => {
    // The same command as npm test (package.json), run with this Node.
    const child = spawn(process.execPath, ['--test', '--test-concurrency=1', 'test/film.test.mjs', 'test/film3d.test.mjs'], { cwd: dir, stdio: ['ignore', 'pipe', 'pipe'] });
    let out = '';
    child.stdout.on('data', (d) => { out += d; });
    child.stderr.on('data', (d) => { out += d; });
    child.on('close', (code) => {
      writeFileSync(join(dir, 'output.txt'), out);
      const expectCode = c.expect ?? 1;
      const problems = [];
      if (code !== expectCode) problems.push(`exit code ${code}, expected ${expectCode}`);
      for (const m of c.messages) if (!m.test(out)) problems.push(`missing message ${m}`);
      for (const m of c.absent || []) if (m.test(out)) problems.push(`unexpected message ${m}`);
      // Frames read as clean by eye: no reported range ("frame A ... to frame B") may contain one.
      for (const clean of c.cleanFrames || []) {
        for (const r of out.matchAll(/frame (\d+) \(t=[^)]*\) to frame (\d+)/g)) {
          if (clean >= Number(r[1]) && clean <= Number(r[2])) problems.push(`clean frame ${clean} is inside a reported range ${r[1]}-${r[2]}`);
        }
      }
      resolveCase({ name: c.name, ok: problems.length === 0, problems, seconds: (Date.now() - started) / 1000 });
    });
  });
}

const selected = (only.length ? cases.filter((c) => only.includes(c.name)) : cases).filter((c) => !skip.includes(c.name));
if (only.length && selected.length !== only.length) {
  console.error(`unknown case: ${only.filter((n) => !cases.some((c) => c.name === n)).join(', ')}`);
  process.exit(2);
}
mkdirSync(casesDir, { recursive: true });
// A few at a time: the time-budget case must not be slowed down by the others into a different result.
const results = [];
const queue = selected.slice();
async function worker() { while (queue.length) results.push(await runCase(queue.shift())); }
await Promise.all(Array.from({ length: jobs }, worker));
results.sort((a, b) => selected.findIndex((c) => c.name === a.name) - selected.findIndex((c) => c.name === b.name));
for (const r of results) {
  console.log(`${r.skipped ? 'SKIP' : r.ok ? 'PASS' : 'FAIL'}  ${r.name.padEnd(28)} ${r.seconds.toFixed(1).padStart(5)} s${r.ok ? '' : '  ' + r.problems.join('; ')}`);
}
const failed = results.filter((r) => !r.ok).length;
console.log(`\n${results.length - failed} of ${results.length} cases behaved as expected (${results.filter((r) => r.skipped).length} skipped: earlier films not on this machine); outputs in ${casesDir}\\<case>\\output.txt`);
process.exitCode = failed ? 1 : 0;

// The kit's own unit tests (selftest/kit.test.mjs), unless cases were named.
if (!only.length) {
  const kitOut = await new Promise((done) => {
    const child = spawn(process.execPath, ['--test', join(HERE, 'kit.test.mjs')], { stdio: ['ignore', 'pipe', 'pipe'] });
    let out = '';
    child.stdout.on('data', (d) => { out += d; });
    child.stderr.on('data', (d) => { out += d; });
    child.on('close', (code) => done({ code, out }));
  });
  writeFileSync(join(casesDir, 'kit-unit-tests.txt'), kitOut.out);
  const pass = (/# pass (\d+)/.exec(kitOut.out) || [0, '?'])[1];
  const fail = (/# fail (\d+)/.exec(kitOut.out) || [0, '?'])[1];
  console.log(`${kitOut.code === 0 ? 'PASS' : 'FAIL'}  kit unit tests: ${pass} passed, ${fail} failed (${join(casesDir, 'kit-unit-tests.txt')})`);
  if (kitOut.code !== 0) process.exitCode = 1;
}