// The 3D acceptance test (code-to-video skill). It is given with the workspace and must not be changed.
//
// For a film made on the kit's 3D stage (film/kit/3d.mjs: stage3d and film3d) it checks the scene, not the pixels:
// Node has no WebGL, so for every frame it asks the stage for its pose and measures it with three.js's own maths
// (projection to the screen, oriented boxes). Nothing behind the camera or under the floor; what the storyboard
// frames is wholly in frame; at rest no part passes through another; labels inside the safe area, apart, off the
// subject; assemblies end with every part in place; the camera jumps only at a declared cut; the same t gives the
// same scene. A film without a 3D stage skips all of it. CONTRACT.md ("3D films") explains every rule.
//
// Run it with: npm test
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const FILM = join(ROOT, 'film', 'film.mjs');
const KIT3D = join(ROOT, 'film', 'kit', '3d.mjs');
const W = 1280, H = 720, FPS = 30, SAFE = 48;
const EDGE = 2;                 // px a part may reach past the frame's edge and still count as in frame
const PIERCE = 0.001;           // m two parts at rest may overlap (rounding), or a part reach below the floor
const LABEL_ON_SUBJECT = 0.25;  // a label may cover at most this share of its badge with the subject
const JUMP_MOVE = 0.06;         // between two frames the camera moves at most this share of its distance ...
const JUMP_TURN = 4;            // ... turns at most this many degrees, and zooms at most 3 degrees of fov,
const JUMP_FOV = 3;             // except across a declared cut

let mod = null, loadError = null, kit = null, THREE = null;
if (existsSync(FILM)) {
  // Timers are refused while the film loads (film.test.mjs reports them), so a stray one cannot keep this test alive.
  const timers = ['setTimeout', 'setInterval', 'setImmediate'].map((k) => [k, globalThis[k]]);
  for (const [k] of timers) globalThis[k] = () => { throw new Error(`a timer (${k}) was started while film/film.mjs was loading`); };
  try { mod = await import(pathToFileURL(FILM).href); } catch (e) { loadError = e && e.message ? e.message : String(e); }
  finally { for (const [k, f] of timers) globalThis[k] = f; }
}
if (mod && existsSync(KIT3D)) {
  kit = await import(pathToFileURL(KIT3D).href);
  ({ THREE } = await import(pathToFileURL(join(ROOT, 'film', 'kit', '3d', 'three.mjs')).href));
}
const made = kit ? kit.stages() : [];
const S = mod && mod.stage;
const is3d = !!(S || made.length);
const skip = !mod ? `not checked: film/film.mjs ${loadError ? 'could not be loaded (see test 1 of film.test.mjs)' : 'does not exist yet'}`
  : !is3d ? 'not a 3D film (no stage3d): nothing to check here' : false;

const fmt = (n) => String(Math.round(n * 1000) / 1000);
const scenes = (mod && Array.isArray(mod.scenes)) ? mod.scenes : [];
const where = (f) => { const t = f / FPS; const s = scenes.find((x) => t >= x.start && t < x.end) || scenes[scenes.length - 1]; return `frame ${f} (t=${fmt(t)} s, scene "${s ? s.name : '?'}")`; };
function failWith(lines, header) {
  const shown = lines.slice(0, 12);
  assert.fail(`${header}\n  ${shown.join('\n  ')}${lines.length > shown.length ? `\n  ... and ${lines.length - shown.length} more` : ''}`);
}
// Runs of frames with the same fault key: one line per run.
function runs(perFrame) {
  const open = new Map(), out = [];
  perFrame.forEach((faults, f) => {
    for (const [key, text] of faults) {
      const r = open.get(key);
      if (r && r.end === f - 1) r.end = f;
      else { const n = { key, start: f, end: f, text }; open.set(key, n); out.push(n); }
    }
  });
  return out.map((r) => `${where(r.start)}${r.end > r.start ? ` to frame ${r.end}` : ''}: ${r.text}`);
}

const ready = is3d && S && S.kind === 'stage3d';
// A film without a 3D stage gets one skipped line; a 3D film every check (each after 3D 1 needs the stage).
const check = skip ? () => {} : (name, fn) => test(name, /^3D [19]\./.test(name) || ready ? {} : { skip: 'not checked: 3D 1 fails first' }, fn);
if (skip) test('3D checks', { skip }, () => {});
const total = mod && mod.meta && Number.isFinite(mod.meta.duration) ? Math.round(mod.meta.duration * FPS) : 0;
let POSES = null;
const poses = () => (POSES ??= Array.from({ length: total }, (_, f) => S.pose(f / FPS)));
const inShot = (t) => (S.shots || []).filter((s) => t >= s.from && t < s.to);
const leaves = (names) => [...new Set(names.flatMap((n) => S.leavesOf(n)))];
function screenBox(P, q) {
  const b = { x0: Infinity, y0: Infinity, x1: -Infinity, y1: -Infinity };
  for (const c of q.corners) { const s = S.project(P, c); b.x0 = Math.min(b.x0, s.x); b.y0 = Math.min(b.y0, s.y); b.x1 = Math.max(b.x1, s.x); b.y1 = Math.max(b.y1, s.y); }
  return b;
}

check('3D 1. the film exports its stage and is built with film3d', () => {
  const lines = [];
  if (!S) lines.push('film/film.mjs makes a 3D stage but does not export it: add `export const stage = S;` (S = stage3d({...}))');
  else if (S.kind !== 'stage3d') lines.push('the export `stage` is not a stage made with stage3d()');
  else {
    if (made.length > 1) lines.push(`the film makes ${made.length} stages; a film has one stage (show different things with the camera, cuts and moves)`);
    if (S.duration === null) lines.push('the stage has no length: build the film with film3d(S, [...scenes]) and export its scenes and duration');
    else if (mod.meta && Math.abs(S.duration - mod.meta.duration) > 1e-9) lines.push(`the stage runs ${S.duration} s but meta.duration is ${mod.meta.duration}; use film3d(...).duration for both`);
  }
  if (lines.length) failWith(lines, 'the 3D stage is not set up as CONTRACT.md ("3D films") says:');
});

check('3D 2. nothing is behind the camera or under the floor', () => {
  const per = poses().map((P) => {
    const out = [];
    if (P.camera.eye.y < 0.02) out.push(['eye', `the camera is under the floor (its height is ${fmt(P.camera.eye.y)} m); raise its pitch or target`]);
    for (const q of P.parts) {
      if (q.opacity < 0.02) continue;
      if (q.corners.some((c) => !S.project(P, c).inFront)) out.push([`behind:${q.name}`, `part "${q.name}" is (partly) behind the camera or closer than its near plane; move the camera back (dist or fit)`]);
    }
    return out;
  });
  const lines = runs(per);
  if (lines.length) failWith(lines, 'the camera is in the wrong place:');
});

check('3D 3. what the storyboard frames is wholly in frame (shots), and the whole subject when no shot says otherwise', () => {
  // A part is checked while it is fully shown and not still entering (a part may slide in across the edge).
  const per = poses().map((P) => {
    const out = [];
    const shots = inShot(P.t);
    const named = shots.length ? leaves(shots.flatMap((s) => s.show)) : null;
    for (const q of P.parts) {
      if ((named && !named.includes(q.name)) || q.opacity < 0.99 || q.entering) continue;
      const b = screenBox(P, q);
      const cut = [['left', -b.x0], ['top', -b.y0], ['right', b.x1 - W], ['bottom', b.y1 - H]].filter(([, d]) => d > EDGE);
      if (cut.length) out.push([`out:${q.name}`, `part "${q.name}" is cut off by the frame (${cut.map(([e, d]) => `${Math.round(d)} px past the ${e} edge`).join(', ')})${named ? '; the shot names it' : '; no shot covers this time, so the whole subject must be in frame (declare a close-up as a shot)'}`]);
    }
    return out;
  });
  const lines = runs(per);
  // Every part a shot names is fully on screen at some time during the shot.
  for (const s of S.shots || []) {
    const f0 = Math.max(0, Math.ceil(s.from * FPS)), f1 = Math.min(total, Math.ceil(s.to * FPS));
    for (const name of leaves(s.show)) {
      if (!poses().slice(f0, f1).some((P) => P.parts.find((q) => q.name === name).opacity >= 0.99)) lines.push(`the shot from ${fmt(s.from)} s to ${fmt(s.to)} s shows part "${name}", but it is never fully on screen then`);
    }
  }
  if (lines.length) failWith(lines, 'parts out of frame (a shot { from, to, show } says what a close-up must show):');
});

// Oriented boxes of parts, and whether two of them overlap by more than PIERCE (separating axis test).
function obb(q) {
  const c = new THREE.Vector3(...q.min.map((v, i) => (v + q.max[i]) / 2)).applyMatrix4(q.world);
  const ax = [new THREE.Vector3(), new THREE.Vector3(), new THREE.Vector3()];
  q.world.extractBasis(ax[0], ax[1], ax[2]);
  const half = q.min.map((v, i) => (q.max[i] - v) / 2 * ax[i].length());
  ax.forEach((a) => a.normalize());
  return { c, ax, half };
}
function pierce(a, b) {
  const T = b.c.clone().sub(a.c);
  const axes = [...a.ax, ...b.ax];
  for (const p of a.ax) for (const r of b.ax) { const x = p.clone().cross(r); if (x.lengthSq() > 1e-10) axes.push(x.normalize()); }
  let least = Infinity;
  for (const L of axes) {
    const ra = a.half.reduce((s, h, i) => s + h * Math.abs(a.ax[i].dot(L)), 0);
    const rb = b.half.reduce((s, h, i) => s + h * Math.abs(b.ax[i].dot(L)), 0);
    least = Math.min(least, ra + rb - Math.abs(T.dot(L)));
    if (least <= PIERCE) return 0;
  }
  return least;
}

check('3D 4. at rest, no part passes through the floor or through another part', () => {
  const per = poses().map((P) => {
    const out = [];
    const still = P.parts.filter((q) => !q.moving && q.opacity >= 0.5);
    const boxes = still.map(obb);
    still.forEach((q, i) => {
      const low = Math.min(...q.corners.map((c) => c.y));
      if (low < -PIERCE) out.push([`floor:${q.name}`, `part "${q.name}" reaches ${Math.round(-low * 1000)} mm below the floor (y = 0); raise it (its at is its middle)`]);
      for (let j = i + 1; j < still.length; j++) {
        const d = pierce(boxes[i], boxes[j]);
        if (d > 0) out.push([`pair:${q.name}|${still[j].name}`, `parts "${q.name}" and "${still[j].name}" pass ${Math.round(d * 1000)} mm into each other; parts may touch, not overlap (check their at, sizes and turn)`]);
      }
    });
    return out;
  });
  const lines = runs(per);
  if (lines.length) failWith(lines, 'parts that pass through each other or the floor while nothing moves them:');
});

check('3D 5. labels stay inside the safe area, apart from each other, off the subject and pointing into the frame', () => {
  const per = poses().map((P) => {
    const out = [];
    const shown = S.labelsAt(P).filter((L) => L.alpha >= 0.5);
    const shots = inShot(P.t);
    const names = shots.length ? leaves(shots.flatMap((s) => s.show)) : undefined;
    const subject = S.subjectBox(P, names);
    shown.forEach((L, i) => {
      const b = L.box;
      if (b.x0 < SAFE || b.y0 < SAFE || b.x1 > W - SAFE || b.y1 > H - SAFE) out.push([`safe:${L.text}`, `label "${L.text}" (box x ${Math.round(b.x0)}-${Math.round(b.x1)}, y ${Math.round(b.y0)}-${Math.round(b.y1)}) is outside the safe area (${SAFE} px from every edge)`]);
      if (!L.anchor.inFront || L.anchor.x < 0 || L.anchor.x > W || L.anchor.y < 0 || L.anchor.y > H) out.push([`anchor:${L.text}`, `label "${L.text}" points at a spot of "${L.part}" that is outside the frame`]);
      for (const M of shown.slice(i + 1)) {
        const c = M.box;
        if (b.x0 < c.x1 && c.x0 < b.x1 && b.y0 < c.y1 && c.y0 < b.y1) out.push([`pair:${L.text}|${M.text}`, `labels "${L.text}" and "${M.text}" overlap; give them different times, or let the kit place them (no pin)`]);
      }
      if (subject) {
        const ix = Math.max(0, Math.min(b.x1, subject.x1) - Math.max(b.x0, subject.x0)), iy = Math.max(0, Math.min(b.y1, subject.y1) - Math.max(b.y0, subject.y0));
        const share = (ix * iy) / ((b.x1 - b.x0) * (b.y1 - b.y0));
        if (share > LABEL_ON_SUBJECT) out.push([`over:${L.text}`, `label "${L.text}" covers the subject (${Math.round(share * 100)} % of its badge lies over it); let the kit place it beside the subject (no pin), or frame the subject smaller`]);
      }
    });
    return out;
  });
  const lines = runs(per);
  if (lines.length) failWith(lines, 'labels in the wrong place:');
});

check('3D 6. every assembly ends with its parts in place, and the film ends with nothing moving', () => {
  const lines = [];
  const near = (P, name) => {
    const q = P.parts.find((x) => x.name === name);
    const rest = S.restCorners(name);
    return Math.max(...q.corners.map((c, i) => c.distanceTo(rest[i])));
  };
  for (const a of S.assemblies) {
    const f = Math.min(total - 1, Math.ceil(a.end * FPS - 1e-9));
    if (a.end * FPS > total - 1 + 1e-9) { lines.push(`the assembly of ${a.names.map((n) => `"${n}"`).join(', ')} ends at ${fmt(a.end)} s, after the film's last frame (${fmt((total - 1) / FPS)} s)`); continue; }
    const P = S.pose(f / FPS);
    for (const n of a.names) {
      for (const leaf of S.leavesOf(n)) {
        if (S.finalHinge(leaf) !== 0) continue;
        const d = near(P, leaf);
        const q = P.parts.find((x) => x.name === leaf);
        if (d > 0.001) lines.push(`${where(f)}: the assembly has ended but part "${leaf}" is ${Math.round(d * 1000)} mm from its place (another move still has it)`);
        else if (q.opacity < 0.99) lines.push(`${where(f)}: the assembly has ended but part "${leaf}" is not fully shown (opacity ${fmt(q.opacity)})`);
      }
    }
  }
  if (total > 0) {
    const last = total - 1;
    const P = S.pose(last / FPS);
    for (const q of P.parts) {
      if (q.moving) lines.push(`${where(last)}: part "${q.name}" is still moving on the last frame; every move ends before the film does (hold the last frame still)`);
      else if (q.opacity < 0.99 && q.opacity > 0.01) lines.push(`${where(last)}: part "${q.name}" is half faded on the last frame (opacity ${fmt(q.opacity)})`);
      else if (S.endAtRest && q.opacity >= 0.99 && S.finalHinge(q.name) === 0) {
        const d = near(P, q.name);
        if (d > 0.001) lines.push(`${where(last)}: part "${q.name}" ends ${Math.round(d * 1000)} mm from its place; the film ends assembled (or say stage3d({ endAtRest: false }))`);
      }
    }
  }
  if (lines.length) failWith(lines, 'assemblies that do not finish:');
});

check('3D 7. the camera moves smoothly and jumps only at a declared cut', () => {
  const lines = [];
  const list = poses();
  for (let f = 1; f < list.length; f++) {
    const a = list[f - 1].camera, b = list[f].camera;
    if (b.cut !== a.cut) continue;   // a cut lies between these frames
    const moved = a.eye.distanceTo(b.eye);
    const dirA = new THREE.Vector3(...a.target).sub(a.eye).normalize(), dirB = new THREE.Vector3(...b.target).sub(b.eye).normalize();
    const turn = Math.acos(Math.max(-1, Math.min(1, dirA.dot(dirB)))) / Math.PI * 180;
    const why = [];
    if (moved > Math.max(0.01, JUMP_MOVE * Math.min(a.dist, b.dist))) why.push(`moves ${fmt(moved)} m (${Math.round(moved / Math.min(a.dist, b.dist) * 100)} % of its distance)`);
    if (turn > JUMP_TURN) why.push(`turns ${fmt(turn)} degrees`);
    if (Math.abs(b.fov - a.fov) > JUMP_FOV) why.push(`changes its field of view by ${fmt(Math.abs(b.fov - a.fov))} degrees`);
    if (why.length) lines.push(`${where(f)}: the camera ${why.join(' and ')} in one frame with no cut; ease the move over more time, or make it a cut(${fmt(f / FPS)}, {...})`);
  }
  if (lines.length) failWith(lines, 'camera jumps:');
});

check('3D 8. the same t gives the same scene', () => {
  const key = (P) => JSON.stringify({
    cam: [...P.camera.eye.toArray(), ...P.camera.target, P.camera.fov].map((v) => Math.round(v * 1e6)),
    parts: P.parts.map((q) => [q.name, Math.round(q.opacity * 1e6), ...q.world.elements.map((v) => Math.round(v * 1e6))]),
    labels: S.labelsAt(P).map((L) => [L.text, Math.round(L.alpha * 1e6), Math.round(L.x * 1e3), Math.round(L.y * 1e3)]),
  });
  const lines = [];
  const list = poses();
  for (let f = 0; f < total && lines.length < 3; f += 23) {
    const other = (f + Math.floor(total / 2)) % total;
    S.pose(other / FPS);
    const again = key(S.pose(f / FPS));
    const twice = key(S.pose(f / FPS));
    if (again !== key(list[f])) lines.push(`${where(f)} gives a different scene when computed again after frame ${other}`);
    else if (twice !== again) lines.push(`${where(f)} gives a different scene when computed twice in a row`);
  }
  if (lines.length) failWith(lines, 'the scene is not a pure function of t (a motion() function that keeps state, or a stage changed while the film runs):');
});

check('3D 9. summary (always passes; read it)', (t) => {
  if (!ready) { t.diagnostic('no 3D summary: the stage is not exported'); return; }
  const list = poses();
  t.diagnostic(`3D stage: ${S.partNames.length} parts (${S.partNames.join(', ')}), ${S.moves.length - S.cameraMoves.length} part moves, ${S.cameraMoves.length} camera moves, ${S.cuts.length} cuts, ${S.labels.length} labels, ${(S.shots || []).length} shots`);
  for (const s of scenes) {
    const fs = list.slice(Math.round(s.start * FPS), Math.min(total, Math.round(s.end * FPS)));
    if (!fs.length) continue;
    const r = (k) => { const v = fs.map((P) => P.camera[k]); return `${fmt(Math.min(...v))}-${fmt(Math.max(...v))}`; };
    const P = fs[Math.max(0, fs.length - 16)];
    const box = S.subjectBox(P);
    const on = P.parts.filter((q) => q.opacity >= 0.5).length;
    t.diagnostic(`scene "${s.name}": camera yaw ${r('yaw')}, pitch ${r('pitch')}, dist ${r('dist')} m; near its end ${on} parts shown${box ? `, subject on screen x ${Math.round(box.x0)}-${Math.round(box.x1)}, y ${Math.round(box.y0)}-${Math.round(box.y1)}` : ''}`);
  }
});
