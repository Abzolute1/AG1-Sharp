// 3D parts: shapes (sizes in metres), materials by role, parts and groups. Plain data, checked when made; the stage
// (stage.mjs) turns them into three.js meshes in the browser and into tested geometry everywhere.
// Axes: X to the right, Y up, Z towards the viewer at yaw 0. The floor is the plane y = 0. Angles in degrees.
import { palette, isLight } from '../theme.mjs';

const finite = (v) => typeof v === 'number' && Number.isFinite(v);
function positive(what, v) {
  if (!finite(v) || v <= 0) throw new Error(`${what} is ${v}; it must be a number of metres above 0`);
  return v;
}
export function vec3(what, v, fallback = [0, 0, 0]) {
  if (v === undefined) return fallback.slice();
  if (!Array.isArray(v) || v.length !== 3 || !v.every(finite)) throw new Error(`${what} is ${JSON.stringify(v)}; it must be [x, y, z] (three finite numbers)`);
  return v.slice();
}

// Shapes. Every shape is centred on its own origin (extrude: its outline's own coordinates), and knows its bounds.
const boxShape = (kind, w, h, d, r) => {
  positive(`${kind} width`, w); positive(`${kind} height`, h); positive(`${kind} depth`, d);
  const radius = Math.max(0.0005, Math.min(r, w / 2 - 0.0001, h / 2 - 0.0001, d / 2 - 0.0001));
  return Object.freeze({ type: 'box', kind, size: [w, h, d], radius, min: [-w / 2, -h / 2, -d / 2], max: [w / 2, h / 2, d / 2] });
};
export const shape = Object.freeze({
  // A box w x h x d (metres) with its edges eased by 2 mm, so they catch the light.
  box: (w, h, d) => boxShape('box', w, h, d, 0.002),
  // A box with rounded edges of radius r (default 12 mm).
  roundedBox: (w, h, d, r = 0.012) => boxShape('roundedBox', w, h, d, r),
  // A board: w wide, h tall, t thick (default 18 mm), its big faces looking along Z. Turn it for a side or a shelf.
  panel: (w, h, t = 0.018) => boxShape('panel', w, h, t, Math.min(0.003, t / 4)),
  // A cylinder of radius r and length h along axis 'y' (default), 'x' or 'z'.
  cylinder: (r, h, { axis = 'y' } = {}) => {
    positive('cylinder radius', r); positive('cylinder length', h);
    if (!['x', 'y', 'z'].includes(axis)) throw new Error(`cylinder axis "${axis}" must be 'x', 'y' or 'z'`);
    const half = { x: [h / 2, r, r], y: [r, h / 2, r], z: [r, r, h / 2] }[axis];
    return Object.freeze({ type: 'cylinder', radius: r, height: h, axis, size: half.map((v) => v * 2), min: half.map((v) => -v), max: half });
  },
  sphere: (r) => {
    positive('sphere radius', r);
    return Object.freeze({ type: 'sphere', radius: r, size: [2 * r, 2 * r, 2 * r], min: [-r, -r, -r], max: [r, r, r] });
  },
  // An outline [[x, y], ...] (metres, at least 3 points, in the XY plane) pushed out `depth` along Z, centred on z = 0,
  // its edges eased by `bevel` (default 3 mm). For brackets, profiles, letters made of straight strokes.
  extrude: (points, depth, { bevel = 0.003 } = {}) => {
    if (!Array.isArray(points) || points.length < 3 || !points.every((p) => Array.isArray(p) && p.length === 2 && p.every(finite))) {
      throw new Error('extrude needs an outline of at least 3 points [[x, y], ...] in metres');
    }
    positive('extrude depth', depth);
    const xs = points.map((p) => p[0]), ys = points.map((p) => p[1]);
    const b = Math.max(0, Math.min(bevel, depth / 3));
    return Object.freeze({ type: 'extrude', points: points.map((p) => p.slice()), depth, bevel: b,
      size: [Math.max(...xs) - Math.min(...xs), Math.max(...ys) - Math.min(...ys), depth],
      min: [Math.min(...xs), Math.min(...ys), -depth / 2], max: [Math.max(...xs), Math.max(...ys), depth / 2] });
  },
});

// Materials by role. Colours are sRGB; `tone` is how the proxy (tests, no-WebGL preview) shades it.
// roughness 0 = mirror, 1 = chalk; metalness 0 or 1. A part's `color` (a palette role such as 'accent', or '#rrggbb')
// replaces the role's colour and keeps its finish.
export const MATERIALS = Object.freeze({
  wood: { color: '#c8a47c', roughness: 0.58, metalness: 0, grain: 'light', clearcoat: 0.12 },
  'wood-dark': { color: '#7b5436', roughness: 0.5, metalness: 0, grain: 'dark', clearcoat: 0.2 },
  metal: { color: '#c3c8cf', roughness: 0.3, metalness: 1 },
  'metal-dark': { color: '#4a4f57', roughness: 0.38, metalness: 1 },
  plastic: { color: '#eceef1', roughness: 0.35, metalness: 0, clearcoat: 0.35 },
  glass: { color: '#d6e4ee', roughness: 0.05, metalness: 0, opacity: 0.3 },
  matte: { color: null, roughness: 0.88, metalness: 0 },   // colour from the palette: see materialOf
  paint: { color: null, roughness: 0.42, metalness: 0, clearcoat: 0.4 },   // the palette's accent, lacquered
});
export const MATERIAL_NAMES = Object.keys(MATERIALS);
const ROLES = ['bg', 'surface', 'line', 'text', 'muted', 'accent', 'accent2', 'good', 'bad'];

// The resolved material of a part: role, colour (#rrggbb), finish.
export function materialOf(role = 'matte', color, pal = palette()) {
  const m = MATERIALS[role];
  if (!m) throw new Error(`material "${role}" does not exist; use one of ${MATERIAL_NAMES.join(', ')}`);
  let c = m.color;
  if (role === 'matte') c = isLight(pal) ? '#d9d5cd' : '#5b6473';
  if (role === 'paint') c = pal.accent;
  if (color !== undefined) {
    if (ROLES.includes(color)) c = pal[color];
    else if (typeof color === 'string' && /^#[0-9a-fA-F]{6}$/.test(color)) c = color;
    else throw new Error(`colour ${JSON.stringify(color)} must be a palette role (${ROLES.join(', ')}) or '#rrggbb'`);
  }
  return Object.freeze({ role, color: c.toLowerCase(), roughness: m.roughness, metalness: m.metalness, opacity: m.opacity ?? 1, grain: m.grain ?? null, clearcoat: m.clearcoat ?? 0 });
}

const NAME = /^[A-Za-z0-9][A-Za-z0-9 _.-]*$/;
function named(kind, name) {
  if (typeof name !== 'string' || !NAME.test(name)) throw new Error(`${kind} name ${JSON.stringify(name)} must be a non-empty word (letters, digits, - _ . and spaces)`);
  return name;
}

// A part: a shape with a material, placed at `at` (metres, its centre; in its group's space) and turned by `turn`
// ([x, y, z] degrees, applied in the order x, y, z) into its assembled place.
export function part(name, shp, { material = 'matte', color, at, turn } = {}) {
  named('part', name);
  if (!shp || !shp.type || !shp.min) throw new Error(`part "${name}": the second argument must be a shape (shape.box(...), shape.panel(...), ...)`);
  materialOf(material, color);   // fails early on an unknown role or colour
  return Object.freeze({ kind: 'part', name, shape: shp, material, color, at: vec3(`part "${name}" at`, at), turn: vec3(`part "${name}" turn`, turn) });
}

// A group: parts (or groups) that move together. Their `at` is relative to the group's own `at`.
export function group(name, children, { at, turn } = {}) {
  named('group', name);
  if (!Array.isArray(children) || !children.length || !children.every((c) => c && (c.kind === 'part' || c.kind === 'group'))) {
    throw new Error(`group "${name}" needs a list of parts or groups`);
  }
  return Object.freeze({ kind: 'group', name, children: Object.freeze(children.slice()), at: vec3(`group "${name}" at`, at), turn: vec3(`group "${name}" turn`, turn) });
}
