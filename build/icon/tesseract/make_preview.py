"""Builds one self-contained preview page: the icon, its sizes, the other tonal variant, and the live spinner.
Run: python -I make_preview.py <icon2 folder> <out html>"""
import base64
import sys

root, out = sys.argv[1], sys.argv[2]


def data(path):
    return 'data:image/png;base64,' + base64.b64encode(open(path, 'rb').read()).decode('ascii')


core = data(root + '/v-core/out/AppIcon-256.png')
core_big = data(root + '/v-core/out/AppIcon-1024.png')
shell = data(root + '/v-shell/out/AppIcon-256.png')
sizes = ''.join('<img src="%s" width="%d" height="%d" alt="%d px">' % (data(root + '/v-core/out/AppIcon-%d.png' % s), s, s, s) for s in (128, 64, 48, 40, 32, 24, 20, 16))

page = r'''<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>AG1 tesseract: icon and spinner</title>
<style>
  body { margin: 0; padding: 28px 32px 40px; background: #141414; color: #ededed; font: 13px/18px "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif; }
  h1 { margin: 0 0 2px; font-size: 17px; line-height: 24px; font-weight: 600; }
  h2 { margin: 28px 0 8px; font-size: 12px; line-height: 16px; font-weight: 400; color: #a6a6a6; }
  p { margin: 0; color: #a6a6a6; max-width: 720px; }
  .panel { background: #1c1c1c; border-radius: 10px; padding: 18px; display: flex; align-items: center; gap: 22px; flex-wrap: wrap; }
  .light { background: #e9eaee; }
  .col { display: flex; flex-direction: column; gap: 10px; }
  .row { display: flex; align-items: center; gap: 12px; }
  .work { display: flex; align-items: center; gap: 8px; color: #a6a6a6; }
  canvas { display: block; }
  small { color: #8a8a8a; }
  b { font-weight: 600; }
</style>
</head>
<body>
<h1>AG1 tesseract</h1>
<p>Drawn from the real figure: 16 corners at (&plusmn;1, &plusmn;1, &plusmn;1, &plusmn;1), brought to three dimensions by perspective along the fourth axis, then seen from one corner. The nearest cell is the large open cube; the farthest cell is the small solid one inside it; the hairlines are the edges that run along the fourth axis.</p>

<h2>Icon</h2>
<div class="panel"><img src="@CORE_BIG@" width="256" height="256" alt="The icon">@SIZES@</div>
<div class="panel light" style="margin-top: 8px;">@SIZES@</div>

<h2>Spinner: two stiff quarter turns, each about one of the cube's three axes chosen at random, then the 4D fold. It rests on the icon's pose between moves.</h2>
<div class="panel">
  <div class="row" id="spinners"></div>
  <div class="col">
    <div class="work"><canvas id="w16" width="16" height="16"></canvas>Working &middot; <span class="clock">0:12</span> &middot; read 2 files, ran a command</div>
    <div class="work"><canvas id="w20" width="20" height="20"></canvas><span style="font-size: 15px; color: #ededed;">Thinking</span></div>
    <div class="work"><canvas id="rest" width="16" height="16"></canvas>Worked for 38s &middot; read 2 files, edited NOTES.md <small>(at rest)</small></div>
  </div>
</div>

<h2>The other tonal reading, for comparison: the near cell lit, the far cell dark</h2>
<div class="panel"><img src="@SHELL@" width="128" height="128" alt="The other variant"><img src="@CORE@" width="128" height="128" alt="The chosen variant"><small>left: the other variant &nbsp; right: the one above</small></div>

<script>
// The reference for the app's spinner. A tesseract has 16 corners and 32 edges (corners that differ in one coordinate).
const V = [];
for (let i = 0; i < 16; i++) V.push([i & 1 ? 1 : -1, i & 2 ? 1 : -1, i & 4 ? 1 : -1, i & 8 ? 1 : -1]);
const E = [];
for (let a = 0; a < 16; a++) for (let b = a + 1; b < 16; b++) { const x = a ^ b; if (x && !(x & (x - 1))) E.push([a, b]); }
const D = 8 / 3;                 // the eye's distance along w; the same as the icon: inner to outer = 5 to 11
const S3 = Math.sqrt(3), Q = Math.PI / 2;

// fold: a turn in the plane of z (vertical on screen) and w. turn: a rigid turn of the whole figure about one of the cube's
// three axes (axis 0, 1 or 2 for x, y, z; angle in radians). A quarter of either brings the figure back onto itself, so every
// move ends on the icon's pose.
function spin(v, axis, angle) {
  const c = Math.cos(angle), s = Math.sin(angle), i = (axis + 1) % 3, j = (axis + 2) % 3, r = v.slice();
  r[i] = v[i] * c - v[j] * s; r[j] = v[i] * s + v[j] * c;
  return r;
}
function corner(p, fold, turn) {
  const c = Math.cos(fold), s = Math.sin(fold);
  const z = p[2] * c - p[3] * s, w = p[2] * s + p[3] * c;
  const f = D / (D - w);
  const r = turn ? spin([p[0], p[1], z], turn.axis, turn.angle) : [p[0], p[1], z];
  const x = r[0] * f, y = r[1] * f, zz = r[2] * f;
  return { u: (x - y) * S3 / 2, v: (x + y) / 2 - zz, w: w, toward: (r[0] + r[1] + r[2]) / S3 };
}
function draw(canvas, fold, turn) {
  const ratio = window.devicePixelRatio || 1, size = canvas.clientWidth || canvas.width;
  if (canvas.width !== Math.round(size * ratio)) { canvas.style.width = canvas.style.height = size + 'px'; canvas.width = canvas.height = Math.round(size * ratio); }
  const g = canvas.getContext('2d');
  g.setTransform(ratio, 0, 0, ratio, 0, 0);
  g.clearRect(0, 0, size, size);
  const unit = size * 0.118;
  const P = V.map(p => corner(p, fold, turn));
  // The core is white: an edge is lighter the deeper it lies along the fourth axis (w = -1 is the far cell, drawn smallest and
  // inside). The far cell's edges are white, the near cell's a quiet grey, the edges between them in between. During the fold
  // the light hands over from one cell to the next without a jump.
  // Within a cell, the edges that face us are lighter than the ones behind, so each cell reads as a cube and not as a wheel.
  const lines = E.map(([a, b]) => {
    const deep = Math.max(0, Math.min(1, (1.15 - (P[a].w + P[b].w) / 2) / 2.3));
    const facing = Math.max(0, Math.min(1, ((P[a].toward + P[b].toward) / 2 + 1.155) / 2.31));
    return { A: P[a], B: P[b], k: deep * (0.4 + 0.6 * Math.sqrt(facing)) };
  }).sort((p, q) => p.k - q.k);
  g.lineCap = 'round';
  for (const l of lines) {
    const k = l.k;
    const tone = Math.round(88 + Math.pow(k, 1.3) * 167);
    g.strokeStyle = 'rgb(' + tone + ',' + tone + ',' + tone + ')';
    g.lineWidth = Math.max(1, size / 44);
    g.beginPath();
    g.moveTo(size / 2 + l.A.u * unit, size / 2 + l.A.v * unit);
    g.lineTo(size / 2 + l.B.u * unit, size / 2 + l.B.v * unit);
    g.stroke();
  }
}
// A firm move: quick to start, hard stop, no bounce.
const firm = x => x < 0.5 ? 8 * x * x * x * x : 1 - Math.pow(-2 * x + 2, 4) / 2;
// A soft move for the fold.
const soft = x => x < 0.5 ? 4 * x * x * x : 1 - Math.pow(-2 * x + 2, 3) / 2;
// The score: turn, hold, turn, hold, fold, hold. Each turn picks its axis and its direction when it starts; it never undoes the
// turn before it, which would read as a wobble. Times in milliseconds.
const SCORE = [['turn', 520], ['hold', 320], ['turn', 520], ['hold', 320], ['fold', 1020], ['hold', 620]];
const state = { beat: 0, since: 0, turn: null, last: null };
function pick() {
  for (;;) {
    const choice = { axis: Math.floor(Math.random() * 3), sign: Math.random() < 0.5 ? -1 : 1 };
    if (!state.last || choice.axis !== state.last.axis || choice.sign === state.last.sign) return choice;
  }
}
function pose(now) {
  let [kind, ms] = SCORE[state.beat];
  while (now - state.since >= ms) {
    state.since += ms;
    state.beat = (state.beat + 1) % SCORE.length;
    [kind, ms] = SCORE[state.beat];
    if (kind === 'turn') { state.turn = pick(); state.last = state.turn; }
  }
  if (kind === 'turn' && !state.turn) { state.turn = pick(); state.last = state.turn; }
  const x = (now - state.since) / ms;
  if (kind === 'turn') return { fold: 0, turn: { axis: state.turn.axis, angle: state.turn.sign * firm(x) * Q } };
  if (kind === 'fold') return { fold: soft(x) * Q, turn: null };
  return { fold: 0, turn: null };
}
const holder = document.getElementById('spinners');
const moving = [16, 20, 24, 32, 64, 128].map(s => { const c = document.createElement('canvas'); c.width = c.height = s; holder.appendChild(c); return c; });
moving.push(document.getElementById('w16'), document.getElementById('w20'));
const still = document.getElementById('rest');
const reduced = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
let seconds = 0, started = null;
function frame(now) {
  if (started === null) { started = now; state.since = 0; }
  const p = reduced ? { fold: 0, turn: null } : pose(now - started);
  for (const c of moving) draw(c, p.fold, p.turn);
  draw(still, 0, null);
  const s = 12 + Math.floor(now / 1000);
  if (s !== seconds) { seconds = s; for (const e of document.querySelectorAll('.clock')) e.textContent = Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0'); }
  requestAnimationFrame(frame);
}
requestAnimationFrame(frame);
</script>
</body>
</html>
'''
page = page.replace('@CORE_BIG@', core_big).replace('@CORE@', core).replace('@SHELL@', shell).replace('@SIZES@', sizes)
open(out, 'w', encoding='utf-8', newline='\n').write(page)
print('written', len(page))
