// Moves by time: parts (place, slide, drop, hinge, motion, assemble, explode) and the camera (orbit, dolly, lookAt,
// cut). Every move is plain data with a start and a length in seconds of film time; the stage evaluates them for any
// t, so a frame never depends on the frames before it. Easing names are the kit's (`ease` in time.mjs).
import { ease, clamp } from '../time.mjs';
import { vec3 } from './parts.mjs';

const finite = (v) => typeof v === 'number' && Number.isFinite(v);
function times(what, start, dur, minDur = 0.05) {
  if (!finite(start) || start < 0) throw new Error(`${what}: start ${start} must be a number of seconds, 0 or more`);
  if (!finite(dur) || dur < minDur) throw new Error(`${what}: length ${dur} must be a number of seconds, at least ${minDur}`);
}
function easing(what, name) {
  if (!ease[name]) throw new Error(`${what}: easing "${name}" does not exist; use one of ${Object.keys(ease).join(', ')}`);
  return name;
}
const DIRS = { above: [0, 1, 0], left: [-1, 0, 0], right: [1, 0, 0], front: [0, 0, 1], back: [0, 0, -1], below: [0, -1, 0] };
function direction(what, from) {
  if (typeof from === 'string') {
    if (!DIRS[from]) throw new Error(`${what}: from "${from}" must be one of ${Object.keys(DIRS).join(', ')} or [x, y, z]`);
    return DIRS[from];
  }
  return vec3(`${what} from`, from);
}

// ---- Part moves -------------------------------------------------------------------------------------------------
// Appears in its place at `at`: fades in while it settles the last 3 cm down onto its spot, over `dur` (0.6 s).
export function place(name, at, { dur = 0.6 } = {}) {
  times(`place("${name}")`, at, dur);
  return Object.freeze({ kind: 'place', name, start: at, dur, enters: true });
}
// Enters from its place plus `from` (metres, world axes; default 0.5 m in front) and slides into place.
export function slide(name, start, dur, { from = [0, 0, 0.5], ease: e = 'out' } = {}) {
  times(`slide("${name}")`, start, dur);
  return Object.freeze({ kind: 'slide', name, start, dur, from: direction(`slide("${name}")`, from), ease: easing(`slide("${name}")`, e), enters: true });
}
// Falls from `height` metres above its place and settles with two small bounces (never below its place).
export function drop(name, start, dur, { height = 0.6 } = {}) {
  times(`drop("${name}")`, start, dur);
  if (!finite(height) || height <= 0) throw new Error(`drop("${name}"): height ${height} must be above 0`);
  return Object.freeze({ kind: 'drop', name, start, dur, height, enters: true });
}
// Turns about a hinge: the line through `pivot` (a point in the part's own coordinates, metres) along `axis`
// ('x', 'y' or 'z' of the part), from `from` to `to` degrees. Before it starts the part is at `from` (default: where
// the previous hinge move of this part left it, else 0); after it ends, at `to`. 0 degrees is its assembled place.
export function hinge(name, start, dur, { axis = 'y', pivot = [0, 0, 0], from, to = 90, ease: e = 'inOut' } = {}) {
  times(`hinge("${name}")`, start, dur);
  if (!['x', 'y', 'z'].includes(axis)) throw new Error(`hinge("${name}"): axis "${axis}" must be 'x', 'y' or 'z'`);
  if (from !== undefined && !finite(from)) throw new Error(`hinge("${name}"): from must be degrees`);
  if (!finite(to)) throw new Error(`hinge("${name}"): to must be degrees`);
  return Object.freeze({ kind: 'hinge', name, start, dur, axis, pivot: vec3(`hinge("${name}") pivot`, pivot), from, to, ease: easing(`hinge("${name}")`, e) });
}
// Your own move: fn(p) for p from 0 to 1 returns { offset: [x, y, z] metres (world axes), turn: [x, y, z] degrees }.
// It must be a pure function of p. Before the start it holds fn(0), after the end fn(1): return zeros there unless
// the part is meant to stay moved.
export function motion(name, start, dur, fn, { ease: e = 'inOut' } = {}) {
  times(`motion("${name}")`, start, dur);
  if (typeof fn !== 'function') throw new Error(`motion("${name}") needs a function p => ({ offset, turn })`);
  return Object.freeze({ kind: 'motion', name, start, dur, fn, ease: easing(`motion("${name}")`, e) });
}
// The parts in `names` enter one after another: each slides (how: 'slide') or drops (how: 'drop') `distance` metres
// from `from` ('above', 'left', 'right', 'front', 'back' or [x, y, z]) over `each` seconds, the next starting `gap`
// seconds after the previous one ends... unless gap is negative (they overlap). Returns the list of moves.
export function assemble(names, start, { each = 0.8, gap = 0.25, from = 'above', distance = 0.5, how = 'slide', ease: e = 'out' } = {}) {
  if (!Array.isArray(names) || !names.length) throw new Error('assemble needs a list of part names');
  if (!['slide', 'drop'].includes(how)) throw new Error(`assemble: how "${how}" must be 'slide' or 'drop'`);
  const dir = direction('assemble', from);
  const len = Math.hypot(...dir) || 1;
  const id = `assemble@${start}`;
  return names.map((n, i) => {
    const s = start + i * (each + gap);
    const m = how === 'drop' ? drop(n, s, each, { height: distance }) : slide(n, s, each, { from: dir.map((v) => (v / len) * distance), ease: e });
    return Object.freeze({ ...m, assembly: id });
  });
}
// Exploded view: the parts move `distance` metres straight out from `centre` (default: the middle of the parts in
// their places) over `dur`, hold `hold` seconds, and come back over `dur`. Total length 2 * dur + hold.
export function explode(names, start, { dur = 1.2, hold = 1.5, distance = 0.3, centre } = {}) {
  if (!Array.isArray(names) || !names.length) throw new Error('explode needs a list of part names');
  times('explode', start, dur);
  if (!finite(hold) || hold < 0) throw new Error('explode: hold must be 0 seconds or more');
  if (!finite(distance) || distance <= 0) throw new Error('explode: distance must be above 0');
  return Object.freeze({ kind: 'explode', names: names.slice(), start, dur, hold, distance, centre: centre === undefined ? undefined : vec3('explode centre', centre), total: 2 * dur + hold });
}

// ---- Camera moves -----------------------------------------------------------------------------------------------
// The camera circles `target` at `dist` metres, at `yaw` degrees around Y (0 = from the front, +Z; 90 = from the
// right, +X) and `pitch` degrees above the floor, with a vertical field of view of `fov` degrees.
// Turns the camera around the target to `yaw` (and `pitch`, if given) degrees.
export function orbit(start, dur, yaw, { pitch, ease: e = 'inOut' } = {}) {
  times('orbit', start, dur, 0);
  if (!finite(yaw)) throw new Error('orbit: yaw must be degrees');
  if (pitch !== undefined && !finite(pitch)) throw new Error('orbit: pitch must be degrees');
  return Object.freeze({ kind: 'orbit', start, dur, to: { yaw, ...(pitch === undefined ? {} : { pitch }) }, ease: easing('orbit', e), camera: true });
}
// Moves the camera to `dist` metres from the target, or ({ fit, on }) to where the parts `on` (default all) in their
// places fill the fraction `fit` of the frame.
export function dolly(start, dur, to, { ease: e = 'inOut' } = {}) {
  times('dolly', start, dur, 0);
  const spec = finite(to) ? { dist: to } : to && finite(to.fit) ? { fit: to.fit, on: to.on, when: to.when } : null;
  if (!spec) throw new Error('dolly: give a distance in metres or { fit: 0.7, on: [names] }');
  return Object.freeze({ kind: 'dolly', start, dur, to: spec, ease: easing('dolly', e), camera: true });
}
// Turns the camera to look at `target`: [x, y, z] or a part's name (the middle of that part in its place).
export function lookAt(start, dur, target, { ease: e = 'inOut' } = {}) {
  times('lookAt', start, dur, 0);
  if (typeof target !== 'string') vec3('lookAt target', target);
  return Object.freeze({ kind: 'lookAt', start, dur, to: { target }, ease: easing('lookAt', e), camera: true });
}
// A cut: at time `at` the camera jumps to new values (any of yaw, pitch, dist or fit/on, target, fov). The only
// way the camera may jump (the 3D tests fail any other jump).
export function cut(at, values = {}) {
  times('cut', at, 0, 0);
  return Object.freeze({ kind: 'cut', start: at, dur: 0, to: { ...values }, camera: true, cut: true });
}

// ---- Evaluation helpers -----------------------------------------------------------------------------------------
// A drop's height above its place as p goes 0 -> 1: a fall (accelerating) to 0 at p = 0.62, then two small bounces.
export function dropHeight(p) {
  p = clamp(p);
  const land = 0.62;
  if (p < land) { const q = p / land; return 1 - q * q; }
  const q = (p - land) / (1 - land);
  return 0.07 * Math.abs(Math.sin(2 * Math.PI * q)) * (1 - q) * (1 - q);
}
// Progress of a move at time t (0 before, 1 after), eased.
export function moveProgress(m, t, name = m.ease || 'inOut') {
  if (m.dur <= 0) return t >= m.start ? 1 : 0;
  return ease[name](clamp((t - m.start) / m.dur));
}
// The end of a move, in seconds.
export const moveEnd = (m) => m.start + (m.kind === 'explode' ? m.total : m.dur);
