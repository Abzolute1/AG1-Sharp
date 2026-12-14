// The 3D stage: parts, moves, a camera and labels, evaluated for any time t with three.js's own maths (pose), and
// drawn into the film's 2D canvas: in a browser with WebGL, as three.js renders it (webgl.mjs); elsewhere (the tests
// in Node, a preview without WebGL) as a flat stand-in made of the same projected geometry. Every frame is a pure
// function of t: the stage keeps no state between frames.
import { THREE } from './three.mjs';
import { W, H, SAFE, palette, isLight, alpha, flat, font } from '../theme.mjs';
import { clamp, ease, span, readSeconds } from '../time.mjs';
import { fade, polyline, fillTextVisible } from '../draw.mjs';
import { badge } from '../marks.mjs';
import { materialOf, vec3 } from './parts.mjs';
import { dropHeight, moveProgress, moveEnd } from './motion.mjs';
import { renderWebGL } from './webgl.mjs';

const DEG = Math.PI / 180;
const ASPECT = W / H;
const UP = new THREE.Vector3(0, 1, 0);
const REGISTRY = [];
// Every stage made so far, in order (the 3D tests find a film's stages here).
export const stages = () => REGISTRY.slice();

// The floor and backdrop colours for a palette.
export function stageColours(pal) {
  const light = isLight(pal);
  return {
    floor: light ? flat('rgba(0, 0, 0, 0.035)', pal.bg) : flat(alpha(pal.text, 0.05), pal.bg),
    glow: light ? '#ffffff' : flat(alpha(pal.text, 0.075), pal.bg),
    grid: light ? flat('rgba(0, 0, 0, 0.16)', pal.bg) : flat(alpha(pal.text, 0.2), pal.bg),
  };
}

// A label: `text` beside the subject with a thin line to a point of a part. `at` is 'centre', 'top', 'front',
// 'left', 'right' or [x, y, z] in the part's own coordinates. On screen from `from` to `to` seconds (it fades in and
// out over 0.4 s inside that span). `side` 'auto' puts it on the side of the subject its point is on; `pin` [x, y]
// fixes the middle of its badge on the screen instead.
export function label(text, { part, at = 'centre', from, to, side = 'auto', pin } = {}) {
  if (typeof text !== 'string' || !text.trim()) throw new Error('label needs a text');
  if (typeof part !== 'string') throw new Error(`label "${text}": give the part it points at ({ part: 'name' })`);
  if (!Number.isFinite(from) || !Number.isFinite(to) || to <= from) throw new Error(`label "${text}": from and to must be seconds, from before to`);
  if (!['auto', 'left', 'right'].includes(side)) throw new Error(`label "${text}": side must be 'auto', 'left' or 'right'`);
  if (typeof at !== 'string') vec3(`label "${text}" at`, at);
  else if (!['centre', 'top', 'front', 'left', 'right'].includes(at)) throw new Error(`label "${text}": at "${at}" must be centre, top, front, left, right or [x, y, z]`);
  if (pin !== undefined && !(Array.isArray(pin) && pin.length === 2 && pin.every(Number.isFinite))) throw new Error(`label "${text}": pin must be [x, y] on the screen`);
  return Object.freeze({ text, part, at, from, to, side, pin });
}

const LABEL_SIZE = 22;
const LABEL_H = LABEL_SIZE * 1.7;
// The badge width the kit's badge() draws for a text, estimated without a canvas (Segoe UI 600 22 px).
const labelWidth = (s) => s.length * LABEL_SIZE * 0.56 + LABEL_SIZE * 1.2;

// ---------------------------------------------------------------------------------------------------------------
export function stage3d({ parts, moves = [], camera = {}, labels = [], shots = [], floor = 'studio', pal = palette(), quality = 2, endAtRest = true } = {}) {
  if (!Array.isArray(parts) || !parts.length) throw new Error('stage3d needs parts: [part(...), group(...), ...]');
  if (!['studio', 'grid', 'none'].includes(floor)) throw new Error(`stage3d floor "${floor}" must be 'studio', 'grid' or 'none'`);
  const colours = stageColours(pal);

  // ---- The parts, flattened: nodes in tree order; parts are the leaves with shapes.
  const nodes = [];
  const byName = new Map();
  (function add(list, parent) {
    for (const d of list) {
      if (!d || (d.kind !== 'part' && d.kind !== 'group')) throw new Error('stage3d parts must be made with part() or group()');
      if (byName.has(d.name)) throw new Error(`two parts or groups are called "${d.name}"; names must be unique`);
      const n = { i: nodes.length, name: d.name, kind: d.kind, def: d, parent, children: [], entrance: null, hinges: [], motions: [], explodes: [], moves: [] };
      if (d.kind === 'part') n.mat = materialOf(d.material, d.color, pal);
      nodes.push(n); byName.set(d.name, n);
      if (parent) parent.children.push(n);
      if (d.kind === 'group') add(d.children, n);
    }
  })(parts, null);
  const leaves = nodes.filter((n) => n.kind === 'part');
  const need = (name, what) => {
    const n = byName.get(name);
    if (!n) throw new Error(`${what} names "${name}", which is not a part or group of this stage (${[...byName.keys()].join(', ')})`);
    return n;
  };
  const leavesOf = (n) => (n.kind === 'part' ? [n] : n.children.flatMap(leavesOf));

  // ---- Moves.
  const flatMoves = [];
  (function flatten(list) { for (const m of list) { if (Array.isArray(m)) flatten(m); else flatMoves.push(m); } })(moves);
  const camMoves = [];
  const assemblies = new Map();
  for (const m of flatMoves) {
    if (!m || !m.kind) throw new Error('stage3d moves must be made with the kit\'s move functions (slide, drop, hinge, orbit, ...)');
    if (m.camera) { camMoves.push(m); continue; }
    if (m.kind === 'explode') {
      for (const nm of m.names) need(nm, 'explode').explodes.push(m);
      continue;
    }
    const n = need(m.name, `${m.kind}("${m.name}")`);
    n.moves.push(m);
    if (m.enters) {
      if (n.entrance) throw new Error(`"${n.name}" enters twice (${n.entrance.kind} at ${n.entrance.start} s and ${m.kind} at ${m.start} s); a part enters once`);
      n.entrance = m;
    } else if (m.kind === 'hinge') n.hinges.push(m);
    else if (m.kind === 'motion') n.motions.push(m);
    if (m.assembly) { if (!assemblies.has(m.assembly)) assemblies.set(m.assembly, []); assemblies.get(m.assembly).push(n.name); }
  }
  for (const n of nodes) {
    n.hinges.sort((a, b) => a.start - b.start);
    let last = 0;
    n.hinges = n.hinges.map((h, k) => {
      if (k > 0 && h.start < n.hinges[k - 1].start + n.hinges[k - 1].dur - 1e-9) throw new Error(`"${n.name}" has two hinge moves at once (from ${n.hinges[k - 1].start} s and ${h.start} s)`);
      const from = h.from ?? last;
      last = h.to;
      return { ...h, from };
    });
  }

  // ---- Matrices of a node at time t (or at rest: t = null).
  const m4 = () => new THREE.Matrix4();
  const euler = (turn) => new THREE.Euler(turn[0] * DEG, turn[1] * DEG, turn[2] * DEG, 'XYZ');
  function hingeAngle(n, t) {
    if (t === null || !n.hinges.length) return null;
    let h = n.hinges[0];
    if (t < h.start) return { h, deg: h.from };
    for (const x of n.hinges) if (t >= x.start) h = x;
    return { h, deg: h.from + (h.to - h.from) * moveProgress(h, t) };
  }
  function localMatrix(n, t) {
    const d = n.def;
    const M = m4().compose(new THREE.Vector3(...d.at), new THREE.Quaternion().setFromEuler(euler(d.turn)), new THREE.Vector3(1, 1, 1));
    const hinge = hingeAngle(n, t);
    if (hinge && hinge.deg !== 0) {
      const p = new THREE.Vector3(...hinge.h.pivot);
      const axis = { x: new THREE.Vector3(1, 0, 0), y: new THREE.Vector3(0, 1, 0), z: new THREE.Vector3(0, 0, 1) }[hinge.h.axis];
      M.multiply(m4().makeTranslation(p.x, p.y, p.z)).multiply(m4().makeRotationAxis(axis, hinge.deg * DEG)).multiply(m4().makeTranslation(-p.x, -p.y, -p.z));
    }
    if (t !== null) {
      for (const mo of n.motions) {
        const r = mo.fn(moveProgress(mo, t));
        if (r && r.turn) M.multiply(m4().makeRotationFromEuler(euler(vec3(`motion("${n.name}") turn`, r.turn))));
      }
    }
    return M;
  }
  // World offset (metres) and own opacity of a node at t, from its entrance, explodes and motions.
  function offsetOf(n, t) {
    const o = new THREE.Vector3();
    let op = 1;
    const e = n.entrance;
    if (e) {
      if (t < e.start) op = 0;
      const p = clamp((t - e.start) / e.dur);
      if (e.kind === 'place') { o.y += 0.03 * (1 - ease.out(p)); op = Math.min(op, ease.out(p)); }
      else if (e.kind === 'slide') { o.addScaledVector(new THREE.Vector3(...e.from), 1 - moveProgress(e, t)); op = Math.min(op, clamp(p / 0.35)); }
      else if (e.kind === 'drop') { o.y += e.height * dropHeight(p); op = Math.min(op, clamp(p / 0.25)); }
    }
    for (const x of n.explodes) {
      const k = progressOf(t, x.start, x.dur) - progressOf(t, x.start + x.dur + x.hold, x.dur);
      if (k > 0) o.addScaledVector(explodeDir(x, n), x.distance * k);
    }
    for (const mo of n.motions) {
      const r = mo.fn(moveProgress(mo, t));
      if (r && r.offset) o.add(new THREE.Vector3(...vec3(`motion("${n.name}") offset`, r.offset)));
    }
    return { offset: o, opacity: op };
  }
  const progressOf = (t, start, dur) => ease.inOut(clamp((t - start) / dur));

  // Rest (assembled) world matrices and boxes, computed once.
  const restWorld = new Map();
  for (const n of nodes) restWorld.set(n, (n.parent ? restWorld.get(n.parent).clone() : m4()).multiply(localMatrix(n, null)));
  const cornersOf = (n, M) => {
    const { min, max } = n.def.shape;
    const out = [];
    for (const x of [min[0], max[0]]) for (const y of [min[1], max[1]]) for (const z of [min[2], max[2]]) out.push(new THREE.Vector3(x, y, z).applyMatrix4(M));
    return out;
  };
  const restBox = (list) => {
    const b = new THREE.Box3();
    for (const n of list) for (const c of cornersOf(n, restWorld.get(n))) b.expandByPoint(c);
    return b;
  };
  const allBox = restBox(leaves);
  const subjectCentre = allBox.getCenter(new THREE.Vector3());
  const subjectRadius = Math.max(0.05, allBox.getSize(new THREE.Vector3()).length() / 2);
  const explodeCache = new Map();
  // A part's way out in an exploded view: straight away from the centre, by a share of `distance` that grows with its
  // rank from the centre (the nearest part 1/n of it, the farthest all of it), so the gaps open evenly whatever the
  // parts' sizes. A part exactly at the centre stays.
  function explodeDir(x, n) {
    let cache = explodeCache.get(x);
    if (!cache) {
      const members = x.names.map((nm) => byName.get(nm));
      const box = restBox(members.flatMap(leavesOf));
      const centre = x.centre ? new THREE.Vector3(...x.centre) : box.getCenter(new THREE.Vector3());
      const away = members.map((m) => [m, restBox(leavesOf(m)).getCenter(new THREE.Vector3()).sub(centre)]);
      const order = away.map(([, v]) => v.length()).sort((a, b) => a - b);
      cache = new Map(away.map(([m, v]) => {
        const len = v.length();
        if (len < 1e-6) return [m, new THREE.Vector3()];
        const rank = order.findIndex((d) => d >= len - 1e-9) + 1;
        return [m, v.multiplyScalar(rank / order.length / len)];
      }));
      explodeCache.set(x, cache);
    }
    return cache.get(n);
  }

  // ---- Camera: initial values and per-property segments.
  const cam0 = { yaw: 30, pitch: 18, fov: 30, fit: 0.62, ...camera };
  const resolveTarget = (target, on) => {
    if (target === undefined || target === 'centre') return restBox(namesToLeaves(on, 'camera on')).getCenter(new THREE.Vector3()).toArray();
    if (typeof target === 'string') return restBox(leavesOf(need(target, 'camera target'))).getCenter(new THREE.Vector3()).toArray();
    return vec3('camera target', target);
  };
  function namesToLeaves(on, what) {
    if (on === undefined) return leaves;
    if (!Array.isArray(on) || !on.length) throw new Error(`${what}: on must be a list of part names`);
    return on.flatMap((nm) => leavesOf(need(nm, what)));
  }
  const camMatrices = (s) => {
    const eye = new THREE.Vector3(
      s.target[0] + s.dist * Math.cos(s.pitch * DEG) * Math.sin(s.yaw * DEG),
      s.target[1] + s.dist * Math.sin(s.pitch * DEG),
      s.target[2] + s.dist * Math.cos(s.pitch * DEG) * Math.cos(s.yaw * DEG));
    const tgt = new THREE.Vector3(...s.target);
    const world = m4().lookAt(eye, tgt, UP).setPosition(eye);
    const view = world.clone().invert();
    const near = clamp(s.dist * 0.04, 0.01, 0.5);
    const far = s.dist + subjectRadius * 8 + 20;
    const top = near * Math.tan(DEG * 0.5 * s.fov);
    const height = 2 * top, width = ASPECT * height, left = -0.5 * width;
    const proj = m4().makePerspective(left, left + width, top, top - height, near, far);
    return { eye, world, view, proj, viewProj: proj.clone().multiply(view), near, far };
  };
  // The distance at which the parts fill `fit` of the frame from (yaw, pitch, target, fov).
  function fitDistance(s, list, fit, when) {
    if (!(fit > 0.05 && fit < 2)) throw new Error(`camera fit ${fit} must be a fraction of the frame, such as 0.6`);
    if (when !== undefined && !(Number.isFinite(when) && when >= 0)) throw new Error(`camera fit when ${when}: give the time (seconds) whose poses to fit`);
    const worlds = when === undefined ? null : worldsAt(when).world;
    const corners = list.flatMap((n) => cornersOf(n, worlds ? worlds.get(n) : restWorld.get(n)));
    const extent = (dist) => {
      const { viewProj, view, near } = camMatrices({ ...s, dist });
      let e = 0;
      for (const c of corners) {
        if (-c.clone().applyMatrix4(view).z < near) return Infinity;
        const p = c.clone().applyMatrix4(viewProj);
        e = Math.max(e, Math.abs(p.x), Math.abs(p.y));
      }
      return e;
    };
    let lo = 0.02, hi = 1000;
    for (let k = 0; k < 70; k++) { const mid = Math.sqrt(lo * hi); if (extent(mid) > fit) lo = mid; else hi = mid; }
    return hi;
  }
  const PROPS = ['yaw', 'pitch', 'dist', 'target', 'fov'];
  const camInit = { yaw: cam0.yaw, pitch: cam0.pitch, fov: cam0.fov, target: resolveTarget(cam0.target, cam0.on) };
  camInit.dist = Number.isFinite(cam0.dist) ? cam0.dist : fitDistance(camInit, namesToLeaves(cam0.on, 'camera on'), cam0.fit, cam0.when);
  const segs = Object.fromEntries(PROPS.map((p) => [p, []]));
  const camState = (t) => {
    const s = {};
    for (const p of PROPS) {
      let v = camInit[p];
      for (const g of segs[p]) {
        if (t < g.start) break;
        const k = g.dur <= 0 ? 1 : ease[g.ease || 'inOut'](clamp((t - g.start) / g.dur));
        v = p === 'target' ? v.map((x, i) => x + (g.to[i] - x) * k) : v + (g.to - v) * k;
      }
      s[p] = v;
    }
    return s;
  };
  // Two passes: first every value given outright (yaw, pitch, fov, target, a distance in metres), then the distances
  // asked for as a fit, each worked out from where the camera looks and stands when that move ends.
  const ordered = camMoves.slice().sort((a, b) => a.start - b.start);
  const push = (m, p, v) => {
    if (p === 'pitch' && !(v > -80 && v < 89)) throw new Error(`${m.kind} at ${m.start} s: pitch ${v} must be between -80 and 89 degrees`);
    if (p === 'fov' && !(v >= 8 && v <= 90)) throw new Error(`${m.kind} at ${m.start} s: fov ${v} must be between 8 and 90 degrees`);
    if (p === 'dist' && !(v > 0)) throw new Error(`${m.kind} at ${m.start} s: dist ${v} must be above 0`);
    segs[p].push({ kind: m.kind, start: m.start, dur: m.dur, to: v, ease: m.ease, cut: !!m.cut });
  };
  for (const m of ordered) {
    for (const p of ['yaw', 'pitch', 'fov']) if (p in m.to) push(m, p, m.to[p]);
    if ('target' in m.to || ('on' in m.to && m.kind === 'cut')) push(m, 'target', resolveTarget(m.to.target, m.to.on));
    if ('dist' in m.to) push(m, 'dist', m.to.dist);
  }
  for (const m of ordered) {
    if ('dist' in m.to || !('fit' in m.to)) continue;
    push(m, 'dist', fitDistance(camState(m.start + m.dur), namesToLeaves(m.to.on, `${m.kind} on`), m.to.fit, m.to.when));
  }
  for (const p of PROPS) {
    segs[p].sort((a, b) => a.start - b.start);
    segs[p].forEach((g, k) => {
      const prev = segs[p][k - 1];
      if (prev && g.start < prev.start + prev.dur - 1e-9) throw new Error(`camera moves ${prev.kind} (${prev.start} s) and ${g.kind} (${g.start} s) both change ${p} at the same time`);
    });
  }
  const cutTimes = camMoves.filter((m) => m.cut).map((m) => m.start).sort((a, b) => a - b);

  // ---- Labels and shots, checked against the parts.
  for (const l of labels) { if (!l || typeof l.text !== 'string') throw new Error('stage3d labels must be made with label()'); need(l.part, `label "${l.text}"`); }
  for (const s of shots) {
    if (!s || !Number.isFinite(s.from) || !Number.isFinite(s.to) || !Array.isArray(s.show)) throw new Error('a shot is { from, to, show: [part names] }');
    for (const nm of s.show) need(nm, 'shot');
  }
  const labelPoint = (l) => {
    const n = byName.get(l.part);
    const box = n.kind === 'part' ? { min: n.def.shape.min, max: n.def.shape.max } : null;
    if (Array.isArray(l.at)) return new THREE.Vector3(...l.at);
    if (!box) return new THREE.Vector3();
    const c = box.min.map((v, i) => (v + box.max[i]) / 2);
    if (l.at === 'top') c[1] = box.max[1];
    if (l.at === 'front') c[2] = box.max[2];
    if (l.at === 'left') c[0] = box.min[0];
    if (l.at === 'right') c[0] = box.max[0];
    return new THREE.Vector3(...c);
  };

  // ---- Pose: everything about the scene at time t.
  function worldsAt(t) {
    const world = new Map();
    const opacity = new Map();
    for (const n of nodes) {
      const parentW = n.parent ? world.get(n.parent) : m4();
      const { offset, opacity: own } = offsetOf(n, t);
      world.set(n, m4().makeTranslation(offset.x, offset.y, offset.z).multiply(parentW.clone().multiply(localMatrix(n, t))));
      opacity.set(n, own * (n.parent ? opacity.get(n.parent) : 1));
    }
    return { world, opacity };
  }
  function pose(t) {
    if (!Number.isFinite(t)) throw new Error(`stage pose: t is ${t}`);
    const s = camState(t);
    const cm = camMatrices(s);
    const { world, opacity } = worldsAt(t);
    const out = [];
    const activeOn = (n) => {
      for (let a = n; a; a = a.parent) {
        for (const m of a.moves) if (t >= m.start && t < m.start + m.dur) return m.enters ? 'entering' : 'moving';
        for (const x of a.explodes) if ((t >= x.start && t < x.start + x.dur) || (t >= x.start + x.dur + x.hold && t < x.start + x.total)) return 'moving';
      }
      return null;
    };
    for (const n of leaves) {
      const state = activeOn(n);
      out.push({ name: n.name, world: world.get(n), opacity: opacity.get(n), min: n.def.shape.min, max: n.def.shape.max, shape: n.def.shape, material: n.mat,
        moving: state !== null, entering: state === 'entering', corners: cornersOf(n, world.get(n)) });
    }
    const lastCut = cutTimes.filter((c) => c <= t + 1e-9).length;
    return { t, camera: { ...s, ...cm, cut: lastCut }, parts: out, nodeWorld: (name) => world.get(byName.get(name)), nodeOpacity: (name) => opacity.get(byName.get(name)) };
  }

  // Screen position [x, y] (pixels) and depth (metres in front of the camera) of a world point.
  function project(P, v) {
    const depth = -v.clone().applyMatrix4(P.camera.view).z;
    const p = v.clone().applyMatrix4(P.camera.viewProj);
    return { x: (p.x + 1) / 2 * W, y: (1 - p.y) / 2 * H, depth, inFront: depth > P.camera.near };
  }
  // The box on screen of the parts drawn at least half opaque ({ x0, y0, x1, y1 }, behind: a corner is behind the camera).
  function subjectBox(P, names) {
    const b = { x0: Infinity, y0: Infinity, x1: -Infinity, y1: -Infinity, behind: false, parts: 0 };
    for (const q of P.parts) {
      if (q.opacity < 0.5 || (names && !names.includes(q.name))) continue;
      b.parts += 1;
      for (const c of q.corners) {
        const s = project(P, c);
        if (!s.inFront) { b.behind = true; continue; }
        b.x0 = Math.min(b.x0, s.x); b.y0 = Math.min(b.y0, s.y); b.x1 = Math.max(b.x1, s.x); b.y1 = Math.max(b.y1, s.y);
      }
    }
    return b.parts ? b : null;
  }

  // ---- Labels: badge places fixed when each label appears (text does not move while it is read), lines follow.
  let layout = null;
  function labelLayout() {
    if (layout) return layout;
    const placed = [];
    const order = labels.map((l, i) => ({ l, i })).sort((a, b) => a.l.from - b.l.from || a.i - b.i);
    for (const { l, i } of order) {
      const w = labelWidth(l.text), h = LABEL_H;
      let x, y, side;
      if (l.pin) { [x, y] = l.pin; side = 'pin'; }
      else {
        const tRef = Math.min(l.from + 0.5, (l.from + l.to) / 2);
        const P = pose(tRef);
        const anchor = project(P, labelPoint(l).applyMatrix4(P.nodeWorld(l.part)));
        const sb = subjectBox(P) || { x0: W / 2, x1: W / 2 };
        side = l.side === 'auto' ? (anchor.x < (sb.x0 + sb.x1) / 2 ? 'left' : 'right') : l.side;
        x = side === 'left' ? Math.min(sb.x0 - 48 - w / 2, anchor.x - 72 - w / 2) : Math.max(sb.x1 + 48 + w / 2, anchor.x + 72 + w / 2);
        x = clamp(x, SAFE.x + w / 2, W - SAFE.x - w / 2);
        y = clamp(anchor.y, SAFE.y + h / 2, H - SAFE.y - h / 2);
        for (let pass = 0; pass < 8; pass++) {
          const hit = placed.find((o) => o.side === side && o.l.from < l.to && l.from < o.l.to && Math.abs(o.y - y) < h + 14 && Math.abs(o.x - x) < (o.w + w) / 2 + 8);
          if (!hit) break;
          y = hit.y + (y >= hit.y ? 1 : -1) * (h + 14);
          if (y > H - SAFE.y - h / 2) y = hit.y - (h + 14);
          y = clamp(y, SAFE.y + h / 2, H - SAFE.y - h / 2);
        }
      }
      placed.push({ l, i, x, y, w, side });
    }
    layout = placed.sort((a, b) => a.i - b.i);
    return layout;
  }
  // The labels at a pose: text, opacity, badge box, anchor on screen.
  function labelsAt(P) {
    return labelLayout().map(({ l, x, y, w, side }) => {
      const a = span(P.t, l.from, l.to, 0.4, 0.4) * clamp(P.nodeOpacity(l.part));
      const anchor = project(P, labelPoint(l).applyMatrix4(P.nodeWorld(l.part)));
      return { text: l.text, part: l.part, alpha: a, x, y, side, box: { x0: x - w / 2, y0: y - LABEL_H / 2, x1: x + w / 2, y1: y + LABEL_H / 2 }, anchor };
    });
  }
  function drawLabels(ctx, P) {
    for (const L of labelsAt(P)) {
      if (L.alpha <= 0.001) continue;
      fade(ctx, L.alpha, () => {
        if (L.anchor.inFront && L.anchor.x > 0 && L.anchor.x < W && L.anchor.y > 0 && L.anchor.y < H) {
          const edge = L.anchor.x < L.x ? L.box.x0 : L.box.x1;
          polyline(ctx, [[edge, L.y], [L.anchor.x, L.anchor.y]], { color: alpha(pal.text, 0.75), width: 2 });
          ctx.beginPath(); ctx.arc(L.anchor.x, L.anchor.y, 6, 0, Math.PI * 2); ctx.fillStyle = pal.bg; ctx.fill();
          ctx.beginPath(); ctx.arc(L.anchor.x, L.anchor.y, 4, 0, Math.PI * 2); ctx.fillStyle = pal.accent; ctx.fill();
        }
        badge(ctx, L.text, L.x, L.y, { color: pal.accent, fill: pal.surface, textColor: pal.text });
      });
    }
  }

  // ---- Drawing.
  function backdrop(ctx) {
    ctx.fillStyle = pal.bg;
    ctx.fillRect(0, 0, W, H);
    const g = ctx.createRadialGradient(W / 2, H * 0.45, 40, W / 2, H * 0.45, W * 0.62);
    g.addColorStop(0, colours.glow);
    g.addColorStop(1, pal.bg);
    ctx.fillStyle = g;
    ctx.fillRect(0, 0, W, H);
  }
  function vignette(ctx) {
    const g = ctx.createRadialGradient(W / 2, H / 2, H * 0.45, W / 2, H / 2, H * 1.05);
    g.addColorStop(0, 'rgba(0, 0, 0, 0)');
    g.addColorStop(1, isLight(pal) ? 'rgba(0, 0, 0, 0.06)' : 'rgba(0, 0, 0, 0.38)');
    ctx.fillStyle = g;
    ctx.fillRect(0, 0, W, H);
  }
  // The stand-in picture: the floor and every part as flat shapes from the same projection, far ones first.
  function drawProxy(ctx, P) {
    if (floor !== 'none') {
      const R = subjectRadius * 3;
      const pts = [];
      for (let k = 0; k < 40; k++) {
        const a = (k / 40) * Math.PI * 2;
        pts.push(project(P, new THREE.Vector3(subjectCentre.x + R * Math.cos(a), 0, subjectCentre.z + R * Math.sin(a))));
      }
      // The floor is ground, not content: bands across the whole width from its far edge down, fading in.
      const seen = pts.filter((p) => p.inFront);
      const top = seen.length ? clamp(Math.min(...seen.map((p) => p.y)), 0, H - 1) : H * 0.55;
      const soft = Math.min(140, H - top);
      const g = ctx.createLinearGradient(0, top, 0, top + soft);
      g.addColorStop(0, alpha(colours.floor, 0));
      g.addColorStop(1, alpha(colours.floor, 0.85));
      ctx.fillStyle = g;
      ctx.fillRect(0, top, W, soft);
      ctx.fillStyle = alpha(colours.floor, 0.85);
      ctx.fillRect(0, top + soft, W, Math.max(1, H - top - soft));
    }
    const light = new THREE.Vector3(-0.5, 0.8, 0.6).applyAxisAngle(UP, P.camera.yaw * DEG).normalize();
    const order = P.parts.filter((q) => q.opacity > 0.002).map((q) => ({ q, d: project(P, q.corners.reduce((s, c) => s.add(c), new THREE.Vector3()).multiplyScalar(1 / 8)).depth })).sort((a, b) => b.d - a.d);
    for (const { q } of order) {
      const scr = q.corners.map((c) => project(P, c));
      if (!scr.every((s) => s.inFront)) continue;
      fade(ctx, clamp(q.opacity * q.material.opacity), () => {
        if (q.shape.type === 'box') {
          // The faces that look at the camera, each shaded by the key light.
          const FACES = [[[0, 1, 3, 2], [-1, 0, 0]], [[4, 6, 7, 5], [1, 0, 0]], [[0, 4, 5, 1], [0, -1, 0]], [[2, 3, 7, 6], [0, 1, 0]], [[0, 2, 6, 4], [0, 0, -1]], [[1, 5, 7, 3], [0, 0, 1]]];
          const rot = new THREE.Matrix3().setFromMatrix4(q.world);
          for (const [idx, nrm] of FACES) {
            const nW = new THREE.Vector3(...nrm).applyMatrix3(rot).normalize();
            const mid = idx.reduce((s, k) => s.add(q.corners[k]), new THREE.Vector3()).multiplyScalar(0.25);
            if (nW.dot(P.camera.eye.clone().sub(mid)) <= 0) continue;
            const k = 0.5 + 0.5 * Math.max(0, nW.dot(light));
            ctx.beginPath();
            idx.forEach((c, j) => (j ? ctx.lineTo(scr[c].x, scr[c].y) : ctx.moveTo(scr[c].x, scr[c].y)));
            ctx.closePath();
            ctx.fillStyle = flat(alpha('#000000', 1 - k), q.material.color);
            ctx.fill();
          }
        } else {
          const hull = convexHull(scr.map((s) => [s.x, s.y]));
          ctx.beginPath();
          hull.forEach(([x, y], j) => (j ? ctx.lineTo(x, y) : ctx.moveTo(x, y)));
          ctx.closePath();
          ctx.fillStyle = flat('rgba(0, 0, 0, 0.18)', q.material.color);
          ctx.fill();
        }
      });
    }
  }
  const browser = (ctx) => typeof document !== 'undefined' && typeof HTMLCanvasElement !== 'undefined' && ctx && ctx.canvas instanceof HTMLCanvasElement;

  const S = {
    kind: 'stage3d',
    pal, floor, quality, endAtRest, colours,
    duration: null,
    nodes: nodes.map((n) => ({ name: n.name, kind: n.kind, parent: n.parent ? n.parent.name : null })),
    partNames: leaves.map((n) => n.name),
    labels: labels.slice(), shots: shots.map((s) => ({ ...s, show: s.show.slice() })),
    moves: flatMoves.slice(), cameraMoves: camMoves.slice(), cuts: cutTimes.slice(),
    assemblies: [...assemblies.entries()].map(([id, names]) => ({ id, names, end: Math.max(...flatMoves.filter((m) => m.assembly === id).map(moveEnd)) })),
    centre: subjectCentre.toArray(), radius: subjectRadius,
    leavesOf: (name) => leavesOf(need(name, 'leavesOf')).map((n) => n.name),
    // The 8 corners (world, metres) of a part in its assembled place.
    restCorners: (name) => cornersOf(need(name, 'restCorners'), restWorld.get(need(name, 'restCorners'))),
    // The angle (degrees) the part's last hinge move leaves it at, or 0.
    finalHinge: (name) => { let a = 0; for (let n = need(name, 'finalHinge'); n; n = n.parent) if (n.hinges.length) a += n.hinges[n.hinges.length - 1].to; return a; },
    pose, project, subjectBox, labelsAt,
    // Draws the whole frame for film time t: backdrop, the 3D picture, vignette and the labels.
    draw(ctx, t) {
      const P = pose(t);
      backdrop(ctx);
      const image = browser(ctx) ? renderWebGL(S, P) : null;
      if (image) {
        ctx.save();
        ctx.imageSmoothingEnabled = true;
        ctx.imageSmoothingQuality = 'high';
        ctx.drawImage(image, 0, 0, W, H);
        ctx.restore();
      } else {
        drawProxy(ctx, P);
      }
      vignette(ctx);
      drawLabels(ctx, P);
      if (browser(ctx)) {
        // The subject is what the current shot names, else every part.
        const shot = shots.find((s) => t >= s.from && t < s.to);
        const box = subjectBox(P, shot ? shot.show.flatMap((nm) => leavesOf(byName.get(nm)).map((n) => n.name)) : undefined);
        globalThis.__film3d = { t, webgl: !!image, subject: box && { x0: box.x0, y0: box.y0, x1: box.x1, y1: box.y1, behind: box.behind }, labels: labelsAt(P).filter((L) => L.alpha >= 0.5).map((L) => L.box) };
      }
    },
  };
  REGISTRY.push(S);
  return S;
}

// The convex hull of points [[x, y], ...] (monotone chain), counter-clockwise.
export function convexHull(points) {
  const p = points.slice().sort((a, b) => a[0] - b[0] || a[1] - b[1]);
  if (p.length < 3) return p;
  const cross = (o, a, b) => (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]);
  const lower = [], upper = [];
  for (const q of p) { while (lower.length >= 2 && cross(lower[lower.length - 2], lower[lower.length - 1], q) <= 0) lower.pop(); lower.push(q); }
  for (const q of p.slice().reverse()) { while (upper.length >= 2 && cross(upper[upper.length - 2], upper[upper.length - 1], q) <= 0) upper.pop(); upper.push(q); }
  return lower.slice(0, -1).concat(upper.slice(0, -1));
}

// A film made on one stage: the stage draws every frame (its time is the film's time) and each scene's `overlay`
// draws the 2D kit parts on top with the scene's own time: film3d(stage, [{ name, dur, overlay(ctx, t, dur) }]).
// Returns { duration, scenes, render(ctx, t) } like timeline(); export the stage too: export const stage = S.
export function film3d(stage, list) {
  if (!stage || stage.kind !== 'stage3d') throw new Error('film3d needs a stage made with stage3d()');
  let s = 0;
  const items = list.map((it) => {
    if (typeof it.name !== 'string' || !(it.dur > 0)) throw new Error('film3d scenes are { name, dur, overlay }');
    const dur = Math.max(1 / 30, Math.round(it.dur * 30) / 30);
    const o = { ...it, dur, start: Math.round(s * 30) / 30, end: Math.round((s + dur) * 30) / 30 };
    s += dur;
    return o;
  });
  const duration = items.length ? items[items.length - 1].end : 0;
  stage.duration = duration;
  return {
    duration,
    scenes: items.map(({ name, start, end }) => ({ name, start, end })),
    // The start of the scene called name, in film seconds.
    at: (name) => { const it = items.find((x) => x.name === name); if (!it) throw new Error(`no scene "${name}"`); return it.start; },
    render(ctx, t) {
      stage.draw(ctx, t);
      let i = items.findIndex((it) => t >= it.start && t < it.end);
      if (i < 0) i = items.length - 1;
      const it = items[i];
      if (it.overlay) it.overlay(ctx, t - it.start, it.dur);
    },
  };
}

// A caption for a 3D film: one line of body text (30 px) at y 638, the middle of the frame, over a soft shade that
// darkens (light palette: lightens) the bottom 190 px, so it reads over the picture. `alpha` fades both.
export function subtitle(ctx, str, { alpha: a = 1, pal = palette() } = {}) {
  if (!String(str).trim() || !(a > 0.001)) return;
  fade(ctx, a, () => {
    const g = ctx.createLinearGradient(0, H - 190, 0, H);
    g.addColorStop(0, alpha(pal.bg, 0));
    g.addColorStop(0.55, alpha(pal.bg, 0.62));
    g.addColorStop(1, alpha(pal.bg, 0.8));
    ctx.fillStyle = g;
    ctx.fillRect(0, H - 190, W, 190);
    ctx.font = font('body'); ctx.fillStyle = pal.text; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    fillTextVisible(ctx, String(str), W / 2, H - SAFE.y - 18);
  });
}

// Seconds a label must stay up (its reading time plus its fades), for planning from/to.
export const labelSeconds = (text) => readSeconds(text) + 0.8;
