// The film's acceptance test (code-to-video skill). It is given with the workspace and must not be changed.
//
// It loads film/film.mjs and runs renderFrame(ctx, t) for every frame of the film against a recording stand-in for a
// Canvas 2D context. Nothing is drawn: every method call and property assignment is recorded and checked the way a
// browser would treat it, so mistakes a browser forgives in silence (a NaN coordinate, an invalid colour, a font
// string it cannot parse) fail here with the frame, the scene and the call named. It then checks the text a viewer
// reads: inside the safe area, on screen long enough, not flashing, not on top of other text. CONTRACT.md explains
// every rule.
//
// Run it with: npm test
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { dirname, join, relative, resolve } from 'node:path';
import { performance as perf } from 'node:perf_hooks';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const FILM = join(ROOT, 'film', 'film.mjs');
const WIDTH = 1280;
const HEIGHT = 720;
const FPS = 30;
const MIN_DURATION = 10;
const MAX_DURATION = 60;
const MIN_SCENES = 3;
const MAX_SCENES = 8;
const MIN_SCENE_SECONDS = 2;
const MIN_DRAW_CALLS = 5;
// The recorder's budget grows with the film: about 67 ms per frame on average (60 s for a 30-second film), at least 30 s.
const BUDGET_MS_PER_FRAME = 1000 / 15;
const MIN_BUDGET_SECONDS = 30;
// Text a viewer reads (see CONTRACT.md, "Text a viewer reads").
const SAFE = 48;                 // px from every edge
const VISIBLE_ALPHA = 0.5;       // a text drawn at this opacity or more is "on screen"
const HELD_FRAMES = 15;          // a text in the same place this long is "held" (0.5 s)
const MIN_READ_SECONDS = 1;      // every text with words stays at least this long ...
const WORDS_PER_SECOND = 3.5;    // ... and about one second per three words (the test allows 3.5)
const FLASH_WINDOW = FPS;        // in any one second ...
const MAX_FLASHES = 3;           // ... a text may appear at most this many times
const OVERLAP_SHARE = 0.25;      // two texts overlap when they share a quarter of the smaller box ...
const OVERLAP_FRAMES = 6;        // ... for this many frames in a row (0.2 s)
const TOO_CLOSE = 0.2;           // two texts one above the other need a gap of a fifth of the smaller one's size
                                 // (the kit's own wrapped lines leave 0.3; a heading on its first line leaves ~0.1)
const DRAWING_METHODS = new Set(['fill', 'stroke', 'fillRect', 'strokeRect', 'fillText', 'strokeText']);
const timeBudget = (frames) => Math.max(MIN_BUDGET_SECONDS, (frames * BUDGET_MS_PER_FRAME) / 1000);
const realNow = perf.now.bind(perf);

// ---------------------------------------------------------------------------------------------------------------
// Values the browser accepts
// ---------------------------------------------------------------------------------------------------------------
const NAMED_COLORS = new Set(('aliceblue antiquewhite aqua aquamarine azure beige bisque black blanchedalmond blue blueviolet brown ' +
  'burlywood cadetblue chartreuse chocolate coral cornflowerblue cornsilk crimson cyan darkblue darkcyan darkgoldenrod darkgray ' +
  'darkgreen darkgrey darkkhaki darkmagenta darkolivegreen darkorange darkorchid darkred darksalmon darkseagreen darkslateblue ' +
  'darkslategray darkslategrey darkturquoise darkviolet deeppink deepskyblue dimgray dimgrey dodgerblue firebrick floralwhite ' +
  'forestgreen fuchsia gainsboro ghostwhite gold goldenrod gray green greenyellow grey honeydew hotpink indianred indigo ivory ' +
  'khaki lavender lavenderblush lawngreen lemonchiffon lightblue lightcoral lightcyan lightgoldenrodyellow lightgray lightgreen ' +
  'lightgrey lightpink lightsalmon lightseagreen lightskyblue lightslategray lightslategrey lightsteelblue lightyellow lime ' +
  'limegreen linen magenta maroon mediumaquamarine mediumblue mediumorchid mediumpurple mediumseagreen mediumslateblue ' +
  'mediumspringgreen mediumturquoise mediumvioletred midnightblue mintcream mistyrose moccasin navajowhite navy oldlace olive ' +
  'olivedrab orange orangered orchid palegoldenrod palegreen paleturquoise palevioletred papayawhip peachpuff peru pink plum ' +
  'powderblue purple rebeccapurple red rosybrown royalblue saddlebrown salmon sandybrown seagreen seashell sienna silver skyblue ' +
  'slateblue slategray slategrey snow springgreen steelblue tan teal thistle tomato turquoise violet wheat white whitesmoke yellow ' +
  'yellowgreen transparent currentcolor').split(' '));
const COLOR_COMPONENT = /^[+-]?(\d+\.?\d*|\.\d+)(e[+-]?\d+)?(%|deg|rad|turn|grad)?$|^none$/;

function colorProblem(value) {
  if (typeof value !== 'string') return `is ${describe(value)}, not a colour string`;
  const s = value.trim().toLowerCase();
  if (/nan|infinity|undefined|null/.test(s)) return `contains "${s.match(/nan|infinity|undefined|null/)[0]}" (a number was not finite when the string was built)`;
  if (/^#([0-9a-f]{3}|[0-9a-f]{4}|[0-9a-f]{6}|[0-9a-f]{8})$/.test(s)) return null;
  if (NAMED_COLORS.has(s)) return null;
  const fn = s.match(/^(rgba?|hsla?|hwb|lab|lch|oklab|oklch)\((.*)\)$/);
  if (fn) {
    const parts = fn[2].split(/[\s,\/]+/).filter(Boolean);
    if (parts.length < 3 || parts.length > 4) return `has ${parts.length} components; ${fn[1]}() takes 3 or 4`;
    const bad = parts.find((p) => !COLOR_COMPONENT.test(p));
    if (bad !== undefined) return `has the component "${bad}", which is not a number`;
    return null;
  }
  return 'is not a CSS colour the browser can parse (use #rrggbb, rgb(), rgba(), hsl(), hsla() or a named colour)';
}

// The opacity a colour adds (1 for gradients and opaque colours), so a text drawn in rgba(255,255,255,0.1) is faint.
function colorAlpha(value) {
  if (typeof value !== 'string') return 1;
  const s = value.trim().toLowerCase();
  if (s === 'transparent') return 0;
  const hex = s.match(/^#([0-9a-f]{4}|[0-9a-f]{8})$/);
  if (hex) return hex[1].length === 4 ? parseInt(hex[1][3] + hex[1][3], 16) / 255 : parseInt(hex[1].slice(6), 16) / 255;
  const fn = s.match(/^(rgba?|hsla?|hwb|lab|lch|oklab|oklch)\((.*)\)$/);
  if (fn) {
    const parts = fn[2].split(/[\s,\/]+/).filter(Boolean);
    if (parts.length === 4) {
      const a = parseFloat(parts[3]);
      if (Number.isFinite(a)) return Math.max(0, Math.min(1, parts[3].endsWith('%') ? a / 100 : a));
    }
  }
  return 1;
}

const FONT_PATTERN = /^\s*(?:(?:normal|italic|oblique|small-caps|bold|bolder|lighter|[1-9]00|ultra-condensed|extra-condensed|condensed|semi-condensed|semi-expanded|expanded|extra-expanded|ultra-expanded)\s+)*(\d*\.?\d+)(px|pt)(?:\s*\/\s*\S+)?\s+(\S.*)$/i;
function fontProblem(value) {
  if (typeof value !== 'string') return `is ${describe(value)}, not a font string`;
  if (/nan|infinity|undefined/i.test(value)) return 'contains NaN, Infinity or undefined (a number was not finite when the string was built)';
  if (/url\(|@font-face/i.test(value)) return 'refers to a web font; only fonts installed on the system may be used';
  const m = value.match(FONT_PATTERN);
  if (!m) return 'is not a CSS font shorthand the browser can parse (write it like "600 48px Segoe UI, sans-serif": optional style and weight, a size in px, then the family)';
  if (Number(m[1]) <= 0) return 'has a size of zero';
  return null;
}

const ENUMS = {
  textAlign: ['start', 'end', 'left', 'right', 'center'],
  textBaseline: ['top', 'hanging', 'middle', 'alphabetic', 'ideographic', 'bottom'],
  lineCap: ['butt', 'round', 'square'],
  lineJoin: ['round', 'bevel', 'miter'],
  direction: ['ltr', 'rtl', 'inherit'],
  imageSmoothingQuality: ['low', 'medium', 'high'],
  fontKerning: ['auto', 'normal', 'none'],
  textRendering: ['auto', 'optimizeSpeed', 'optimizeLegibility', 'geometricPrecision'],
  fontVariantCaps: ['normal', 'small-caps', 'all-small-caps', 'petite-caps', 'all-petite-caps', 'unicase', 'titling-caps'],
  fontStretch: ['ultra-condensed', 'extra-condensed', 'condensed', 'semi-condensed', 'normal', 'semi-expanded', 'expanded', 'extra-expanded', 'ultra-expanded'],
  globalCompositeOperation: ['source-over', 'source-in', 'source-out', 'source-atop', 'destination-over', 'destination-in',
    'destination-out', 'destination-atop', 'lighter', 'copy', 'xor', 'multiply', 'screen', 'overlay', 'darken', 'lighten',
    'color-dodge', 'color-burn', 'hard-light', 'soft-light', 'difference', 'exclusion', 'hue', 'saturation', 'color', 'luminosity'],
};

function describe(value) {
  if (value === undefined) return 'undefined';
  if (value === null) return 'null';
  if (typeof value === 'number') return String(value);
  if (typeof value === 'string') return JSON.stringify(value.length > 60 ? value.slice(0, 57) + '...' : value);
  if (Array.isArray(value)) return `[${value.map(describe).join(',')}]`;
  if (value && value.__standIn) return value.__standIn;
  return typeof value;
}

function fmt(n) {
  return Number.isFinite(n) ? String(Math.round(n * 1000) / 1000) : String(n);
}

// ---------------------------------------------------------------------------------------------------------------
// The recording stand-in for CanvasRenderingContext2D
// ---------------------------------------------------------------------------------------------------------------
class Violation extends Error {}
class BrowserError extends Error {}

const IDENTITY = [1, 0, 0, 1, 0, 0];
function multiply(m, n) {
  return [
    m[0] * n[0] + m[2] * n[1], m[1] * n[0] + m[3] * n[1],
    m[0] * n[2] + m[2] * n[3], m[1] * n[2] + m[3] * n[3],
    m[0] * n[4] + m[2] * n[5] + m[4], m[1] * n[4] + m[3] * n[5] + m[5],
  ];
}
function intersect(a, b) {
  const r = { x0: Math.max(a.x0, b.x0), y0: Math.max(a.y0, b.y0), x1: Math.min(a.x1, b.x1), y1: Math.min(a.y1, b.y1) };
  return r.x0 < r.x1 && r.y0 < r.y1 ? r : null;
}
function apply(m, x, y) {
  return [m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]];
}

function defaultState() {
  return {
    matrix: IDENTITY.slice(), fillStyle: '#000000', strokeStyle: '#000000', globalAlpha: 1, lineWidth: 1,
    lineCap: 'butt', lineJoin: 'miter', miterLimit: 10, lineDashOffset: 0, lineDash: [], shadowBlur: 0,
    shadowColor: 'rgba(0, 0, 0, 0)', shadowOffsetX: 0, shadowOffsetY: 0, font: '10px sans-serif', textAlign: 'start',
    textBaseline: 'alphabetic', direction: 'ltr', letterSpacing: '0px', wordSpacing: '0px', fontKerning: 'auto',
    fontStretch: 'normal', fontVariantCaps: 'normal', textRendering: 'auto', imageSmoothingEnabled: true,
    imageSmoothingQuality: 'low', globalCompositeOperation: 'source-over', filter: 'none',
  };
}

function fontSizePx(font) {
  const m = String(font).match(FONT_PATTERN);
  if (!m) return 10;
  return m[2].toLowerCase() === 'pt' ? Number(m[1]) * 4 / 3 : Number(m[1]);
}

function measure(state, text) {
  const size = fontSizePx(state.font);
  const mono = /mono|consolas|courier|menlo/i.test(state.font);
  const bold = /\b(bold|bolder|[6-9]00)\b/i.test(state.font);
  let width = 0;
  for (const ch of String(text)) {
    let w;
    if (mono) w = 0.6;
    else if (ch === ' ') w = 0.28;
    else if ('iljI.,:;!|\'`'.includes(ch)) w = 0.28;
    else if ('mwMW'.includes(ch)) w = 0.86;
    else if (/[A-Z]/.test(ch)) w = 0.66;
    else if (/[0-9]/.test(ch)) w = 0.56;
    else if (/[a-z]/.test(ch)) w = 0.52;
    else w = 0.62;
    width += w * size * (bold ? 1.06 : 1);
  }
  const spacing = parseFloat(state.letterSpacing) || 0;
  width += spacing * [...String(text)].length;
  return {
    width,
    actualBoundingBoxLeft: 0, actualBoundingBoxRight: width,
    actualBoundingBoxAscent: 0.72 * size, actualBoundingBoxDescent: 0.2 * size,
    fontBoundingBoxAscent: 0.92 * size, fontBoundingBoxDescent: 0.24 * size,
    emHeightAscent: 0.8 * size, emHeightDescent: 0.2 * size,
    hangingBaseline: 0.8 * size, alphabeticBaseline: 0, ideographicBaseline: -0.2 * size,
  };
}

// Numeric parameter positions per method (true = required, false = optional); browsers throw a TypeError when a
// required argument is missing and silently skip the call when a numeric argument is not finite.
const SIGNATURES = {
  save: [], restore: [], beginPath: [], closePath: [], resetTransform: [], reset: [],
  translate: [true, true], scale: [true, true], rotate: [true], transform: [true, true, true, true, true, true],
  clearRect: [true, true, true, true], fillRect: [true, true, true, true], strokeRect: [true, true, true, true],
  moveTo: [true, true], lineTo: [true, true], rect: [true, true, true, true],
  quadraticCurveTo: [true, true, true, true], bezierCurveTo: [true, true, true, true, true, true],
  arc: [true, true, true, true, true], arcTo: [true, true, true, true, true],
  ellipse: [true, true, true, true, true, true, true],
};

function createRecorder({ capture }) {
  const hash = createHash('sha1');
  const calls = capture ? [] : null;
  const texts = [];
  const violations = [];
  let callIndex = 0;
  let drawCalls = 0;
  let standIns = 0;
  let state = defaultState();
  const stack = [];
  const canvas = Object.freeze({ width: WIDTH, height: HEIGHT, __standIn: 'canvas' });

  function record(text) {
    callIndex += 1;
    hash.update(text);
    hash.update('\n');
    if (calls) calls.push(text);
    return callIndex;
  }
  function violate(index, callText, message) {
    violations.push({ index, call: callText, message });
  }
  function signature(name, args) {
    return `${name}(${args.map(describe).join(', ')})`;
  }
  function checkNumbers(name, args, spec, index, text) {
    spec.forEach((required, i) => {
      if (i >= args.length || args[i] === undefined) {
        if (required) throw new BrowserError(`${text}: ${name}() needs ${spec.filter(Boolean).length} arguments; argument ${i + 1} is missing (a browser throws TypeError)`);
        return;
      }
      const v = args[i];
      if (typeof v !== 'number') violate(index, text, `argument ${i + 1} is ${describe(v)}, not a number`);
      else if (!Number.isFinite(v)) violate(index, text, `argument ${i + 1} is ${v}; a browser silently skips this call`);
    });
  }
  function gradient(kind, args) {
    const id = `${kind}#${++standIns}`;
    const stops = [];
    return {
      __standIn: id,
      addColorStop(offset, color) {
        const text = `${id}.addColorStop(${describe(offset)}, ${describe(color)})`;
        const index = record(text);
        if (typeof offset !== 'number' || !Number.isFinite(offset)) violate(index, text, `the offset ${describe(offset)} is not a finite number`);
        else if (offset < 0 || offset > 1) throw new BrowserError(`${text}: the offset ${fmt(offset)} is outside 0 to 1 (a browser throws IndexSizeError)`);
        const problem = colorProblem(color);
        if (problem) throw new BrowserError(`${text}: the colour ${problem} (a browser throws SyntaxError)`);
        stops.push([offset, color]);
      },
    };
  }

  // What the frame shows of earlier text: a clip region (save/restore keep it) and opaque rectangles drawn over it.
  let clipBox = null;
  let pathBox = null;
  const clipStack = [];
  // Everything drawn, in order, as boxes on the canvas: { kind: 'fill' | 'stroke' | 'text', x0, y0, x1, y1, color,
  // alpha } (a text layer points at its entry in texts). Used for balance, contrast and what lies over a text.
  const layers = [];
  const CANVAS = { x0: 0, y0: 0, x1: WIDTH, y1: HEIGHT };
  function addLayer(kind, b, paint, extra = {}) {
    if (!b) return;
    let r = clipBox ? intersect(b, clipBox) : b;
    r = r && intersect(r, CANVAS);
    if (!r) return;
    const color = typeof paint === 'string' ? paint : null;
    layers.push({ kind, ...r, color, alpha: Math.max(0, Math.min(1, state.globalAlpha * (color ? colorAlpha(color) : 1))), ...extra });
  }
  function rectBox(a) {
    if (!a.slice(0, 4).every(Number.isFinite)) return null;
    const pts = [[a[0], a[1]], [a[0] + a[2], a[1]], [a[0], a[1] + a[3]], [a[0] + a[2], a[1] + a[3]]].map(([x, y]) => apply(state.matrix, x, y));
    const xs = pts.map((p) => p[0]), ys = pts.map((p) => p[1]);
    return { x0: Math.min(...xs), y0: Math.min(...ys), x1: Math.max(...xs), y1: Math.max(...ys) };
  }
  function grow(b, d) {
    return b ? { x0: b.x0 - d, y0: b.y0 - d, x1: b.x1 + d, y1: b.y1 + d } : null;
  }
  function addPoint(x, y) {
    if (!Number.isFinite(x) || !Number.isFinite(y)) return;
    const [px, py] = apply(state.matrix, x, y);
    pathBox = pathBox ? { x0: Math.min(pathBox.x0, px), y0: Math.min(pathBox.y0, py), x1: Math.max(pathBox.x1, px), y1: Math.max(pathBox.y1, py) } : { x0: px, y0: py, x1: px, y1: py };
  }
  let pathParts = 0;   // subpaths in the current path: a fill of several (dots, bars) is not one solid shape
  function trackPath(name, a) {
    if (name === 'beginPath') pathParts = 0;
    else if (name === 'moveTo' || name === 'rect' || name === 'roundRect') pathParts += 1;
    else if ((name === 'arc' || name === 'ellipse' || name === 'lineTo') && pathParts === 0) pathParts = 1;
    switch (name) {
      case 'beginPath': pathBox = null; break;
      case 'moveTo': case 'lineTo': addPoint(a[0], a[1]); break;
      case 'quadraticCurveTo': addPoint(a[0], a[1]); addPoint(a[2], a[3]); break;
      case 'bezierCurveTo': addPoint(a[0], a[1]); addPoint(a[2], a[3]); addPoint(a[4], a[5]); break;
      case 'rect': case 'roundRect': addPoint(a[0], a[1]); addPoint(a[0] + a[2], a[1] + a[3]); addPoint(a[0] + a[2], a[1]); addPoint(a[0], a[1] + a[3]); break;
      case 'arc': case 'arcTo': { const r = name === 'arc' ? a[2] : a[4]; addPoint(a[0] - r, a[1] - r); addPoint(a[0] + r, a[1] + r); addPoint(a[0] - r, a[1] + r); addPoint(a[0] + r, a[1] - r); break; }
      case 'ellipse': addPoint(a[0] - a[2], a[1] - a[3]); addPoint(a[0] + a[2], a[1] + a[3]); addPoint(a[0] - a[2], a[1] + a[3]); addPoint(a[0] + a[2], a[1] - a[3]); break;
      case 'clip': {
        const b = pathBox ?? { x0: 0, y0: 0, x1: 0, y1: 0 };
        clipBox = clipBox ? (intersect(clipBox, b) ?? { x0: 0, y0: 0, x1: 0, y1: 0 }) : b;
        break;
      }
      default: break;
    }
  }
  // An opaque (or partly opaque) rectangle in one colour hides the text drawn before it underneath.
  function cover(a) {
    if (state.globalCompositeOperation !== 'source-over' || typeof state.fillStyle !== 'string') return;
    const m = state.matrix;
    if (Math.abs(m[1]) > 1e-9 || Math.abs(m[2]) > 1e-9 || !a.slice(0, 4).every(Number.isFinite)) return;
    const [x0, y0] = apply(m, a[0], a[1]);
    const [x1, y1] = apply(m, a[0] + a[2], a[1] + a[3]);
    let region = { x0: Math.min(x0, x1), y0: Math.min(y0, y1), x1: Math.max(x0, x1), y1: Math.max(y0, y1) };
    if (clipBox) region = intersect(region, clipBox);
    const k = Math.max(0, Math.min(1, state.globalAlpha * colorAlpha(state.fillStyle)));
    if (!region || k <= 0) return;
    for (const tx of texts) {
      if (tx.x0 >= region.x0 - 1 && tx.x1 <= region.x1 + 1 && tx.y0 >= region.y0 - 1 && tx.y1 <= region.y1 + 1) tx.alpha *= 1 - k;
    }
    for (const l of layers) {
      if (l.kind !== 'text' && l.x0 >= region.x0 - 1 && l.x1 <= region.x1 + 1 && l.y0 >= region.y0 - 1 && l.y1 <= region.y1 + 1) l.alpha *= 1 - k;
    }
  }

  const methods = {
    save() { stack.push({ ...state, matrix: state.matrix.slice(), lineDash: state.lineDash.slice() }); clipStack.push(clipBox); },
    restore() { if (stack.length) { state = stack.pop(); clipBox = clipStack.pop(); } },
    reset() { state = defaultState(); stack.length = 0; clipStack.length = 0; clipBox = null; pathBox = null; },
    translate(x, y) { state.matrix = multiply(state.matrix, [1, 0, 0, 1, x, y]); },
    scale(x, y) { state.matrix = multiply(state.matrix, [x, 0, 0, y, 0, 0]); },
    rotate(a) { const c = Math.cos(a), s = Math.sin(a); state.matrix = multiply(state.matrix, [c, s, -s, c, 0, 0]); },
    transform(a, b, c, d, e, f) { state.matrix = multiply(state.matrix, [a, b, c, d, e, f]); },
    resetTransform() { state.matrix = IDENTITY.slice(); },
    getTransform() { const [a, b, c, d, e, f] = state.matrix; return { a, b, c, d, e, f, m11: a, m12: b, m21: c, m22: d, m41: e, m42: f, is2D: true, __standIn: 'DOMMatrix' }; },
    measureText(text) { return measure(state, text); },
    getLineDash() { return state.lineDash.slice(); },
    isPointInPath() { return false; },
    isPointInStroke() { return false; },
    getContextAttributes() { return { alpha: true, colorSpace: 'srgb', desynchronized: false, willReadFrequently: false }; },
  };
  const passthrough = new Set(['beginPath', 'closePath', 'moveTo', 'lineTo', 'quadraticCurveTo', 'bezierCurveTo', 'rect',
    'clearRect', 'fillRect', 'strokeRect', 'fill', 'stroke', 'clip', 'arcTo', 'arc', 'ellipse', 'roundRect',
    'fillText', 'strokeText', 'setLineDash', 'setTransform', 'createLinearGradient', 'createRadialGradient',
    'createConicGradient', 'drawFocusIfNeeded']);
  const unsupported = {
    drawImage: 'the film has no image assets and no DOM to make one; draw with paths, rectangles and text',
    createPattern: 'patterns need an image source, which the film does not have; draw the repeat with a loop',
    getImageData: 'reading pixels back is not available; keep everything a pure function of t',
    putImageData: 'pixel writes are not available; draw with paths, rectangles and text',
    createImageData: 'pixel buffers are not available; draw with paths, rectangles and text',
  };

  function call(name, args) {
    const text = signature(name, args);
    const index = record(text);
    trackPath(name, args);
    if (unsupported[name]) throw new Violation(`${text}: ${name}() is not available: ${unsupported[name]}`);
    if (SIGNATURES[name]) checkNumbers(name, args, SIGNATURES[name], index, text);
    switch (name) {
      case 'arc':
        if (args[2] < 0) throw new BrowserError(`${text}: the radius ${fmt(args[2])} is negative (a browser throws IndexSizeError); clamp it with Math.max(0, r)`);
        break;
      case 'arcTo':
        if (args[4] < 0) throw new BrowserError(`${text}: the radius ${fmt(args[4])} is negative (a browser throws IndexSizeError)`);
        break;
      case 'ellipse':
        if (args[2] < 0 || args[3] < 0) throw new BrowserError(`${text}: a radius is negative (a browser throws IndexSizeError); clamp it with Math.max(0, r)`);
        break;
      case 'roundRect': {
        checkNumbers(name, args, [true, true, true, true], index, text);
        const radii = args[4] === undefined ? [0] : Array.isArray(args[4]) ? args[4] : [args[4]];
        if (radii.length < 1 || radii.length > 4) throw new BrowserError(`${text}: roundRect takes 1 to 4 radii (a browser throws RangeError)`);
        for (const r of radii) {
          if (typeof r !== 'number' || !Number.isFinite(r)) violate(index, text, `the radius ${describe(r)} is not a finite number`);
          else if (r < 0) throw new BrowserError(`${text}: the radius ${fmt(r)} is negative (a browser throws RangeError)`);
        }
        break;
      }
      case 'setLineDash': {
        const list = args[0];
        if (!Array.isArray(list)) { violate(index, text, 'setLineDash() takes an array of numbers'); break; }
        if (list.some((v) => typeof v !== 'number' || !Number.isFinite(v) || v < 0)) violate(index, text, 'every dash length must be a finite number of 0 or more; a browser ignores this call');
        else state.lineDash = list.slice();
        break;
      }
      case 'setTransform': {
        let m;
        if (args.length === 0) m = IDENTITY.slice();
        else if (args.length === 1 && args[0] && typeof args[0] === 'object') {
          const o = args[0];
          m = [o.a ?? o.m11 ?? 1, o.b ?? o.m12 ?? 0, o.c ?? o.m21 ?? 0, o.d ?? o.m22 ?? 1, o.e ?? o.m41 ?? 0, o.f ?? o.m42 ?? 0];
        } else {
          checkNumbers(name, args, [true, true, true, true, true, true], index, text);
          m = args.slice(0, 6);
        }
        if (m.every((v) => typeof v === 'number' && Number.isFinite(v))) state.matrix = m;
        else violate(index, text, 'the matrix has a value that is not a finite number');
        break;
      }
      case 'createLinearGradient':
        checkNumbers(name, args, [true, true, true, true], index, text);
        return gradient('linearGradient', args);
      case 'createRadialGradient':
        checkNumbers(name, args, [true, true, true, true, true, true], index, text);
        if (args[2] < 0 || args[5] < 0) throw new BrowserError(`${text}: a radius is negative (a browser throws IndexSizeError)`);
        return gradient('radialGradient', args);
      case 'createConicGradient':
        checkNumbers(name, args, [true, true, true], index, text);
        return gradient('conicGradient', args);
      case 'fill': case 'stroke': case 'clip': {
        const rule = typeof args[0] === 'string' ? args[0] : args[1];
        if (args[0] !== undefined && typeof args[0] !== 'string') violate(index, text, `${name}() was given ${describe(args[0])}; Path2D is not available, build the path on the context and call ${name}() or ${name}('evenodd')`);
        if (rule !== undefined && rule !== 'nonzero' && rule !== 'evenodd') violate(index, text, `the fill rule ${describe(rule)} is neither "nonzero" nor "evenodd"`);
        break;
      }
      case 'fillText': case 'strokeText': {
        if (args.length < 3) throw new BrowserError(`${text}: ${name}() needs the text, x and y (a browser throws TypeError)`);
        checkNumbers(name, args.slice(1), [true, true, false], index, text);
        const str = args[0] === undefined || args[0] === null ? '' : String(args[0]);
        if (typeof args[0] !== 'string' && typeof args[0] !== 'number') violate(index, text, `the text is ${describe(args[0])}, not a string`);
        else if (str.trim() === '') violate(index, text, 'draws an empty string');
        else if (/undefined|NaN|\[object /.test(str)) violate(index, text, `the text contains "${str.match(/undefined|NaN|\[object /)[0]}"`);
        const maxWidth = args[3];
        if (maxWidth !== undefined && typeof maxWidth === 'number' && maxWidth <= 0) violate(index, text, `maxWidth ${fmt(maxWidth)} is not positive; a browser draws nothing`);
        const [x, y] = [args[1], args[2]];
        if (Number.isFinite(x) && Number.isFinite(y) && str.trim() !== '') {
          const size = fontSizePx(state.font);
          let w = measure(state, str).width;
          if (typeof maxWidth === 'number' && maxWidth > 0) w = Math.min(w, maxWidth);
          const rtl = state.direction === 'rtl';
          const align = state.textAlign === 'start' ? (rtl ? 'right' : 'left') : state.textAlign === 'end' ? (rtl ? 'left' : 'right') : state.textAlign;
          const left = align === 'left' ? x : align === 'right' ? x - w : x - w / 2;
          const top = { top: y, hanging: y - 0.1 * size, middle: y - 0.5 * size, alphabetic: y - 0.8 * size, ideographic: y - 0.9 * size, bottom: y - size }[state.textBaseline] ?? y - 0.8 * size;
          const corners = [[left, top], [left + w, top], [left, top + size], [left + w, top + size]].map(([px, py]) => apply(state.matrix, px, py));
          const xs = corners.map((c) => c[0]);
          const ys = corners.map((c) => c[1]);
          const box = { x0: Math.min(...xs), y0: Math.min(...ys), x1: Math.max(...xs), y1: Math.max(...ys) };
          if (box.x1 <= 0 || box.x0 >= WIDTH || box.y1 <= 0 || box.y0 >= HEIGHT) {
            violate(index, text, `the text lies fully outside the 1280x720 canvas (its box on the canvas is x ${fmt(box.x0)} to ${fmt(box.x1)}, y ${fmt(box.y0)} to ${fmt(box.y1)}, after the current transform); skip text that is not visible`);
          }
          const paint = name === 'fillText' ? state.fillStyle : state.strokeStyle;
          // Text clipped away entirely is not seen.
          const seen = !clipBox || intersect(clipBox, box);
          const own = state.globalAlpha * colorAlpha(paint);
          const entry = { text: str, x0: box.x0, y0: box.y0, x1: box.x1, y1: box.y1, size: size * Math.hypot(state.matrix[0], state.matrix[1]), alpha: seen ? own : 0, own, color: typeof paint === 'string' ? paint : null };
          texts.push(entry);
          if (seen) layers.push({ kind: 'text', x0: box.x0, y0: box.y0, x1: box.x1, y1: box.y1, ref: entry });
        }
        break;
      }
    }
    const scale = Math.hypot(state.matrix[0], state.matrix[1]);
    if (name === 'fill') addLayer('fill', pathBox, state.fillStyle, { parts: pathParts });
    else if (name === 'stroke') addLayer('stroke', grow(pathBox, (state.lineWidth * scale) / 2), state.strokeStyle);
    else if (name === 'strokeRect') addLayer('stroke', grow(rectBox(args), (state.lineWidth * scale) / 2), state.strokeStyle);
    if (name === 'fillRect') { cover(args); addLayer('fill', rectBox(args), state.fillStyle); }
    if (DRAWING_METHODS.has(name)) drawCalls += 1;
    return undefined;
  }

  function setProperty(name, value) {
    const text = `${name} = ${describe(value)}`;
    const index = record(text);
    let problem = null;
    switch (name) {
      case 'fillStyle': case 'strokeStyle':
        if (value && typeof value === 'object' && value.__standIn && /Gradient#/.test(value.__standIn)) break;
        problem = colorProblem(value);
        if (problem) problem = `the colour ${problem}; a browser ignores the assignment and keeps the previous colour`;
        break;
      case 'shadowColor':
        problem = colorProblem(value);
        if (problem) problem = `the colour ${problem}`;
        break;
      case 'font':
        problem = fontProblem(value);
        if (problem) problem = `the font ${problem}; a browser ignores the assignment and keeps the previous font`;
        break;
      case 'globalAlpha':
        if (typeof value !== 'number' || !Number.isFinite(value)) problem = `globalAlpha is ${describe(value)}, not a finite number`;
        else if (value < 0 || value > 1) problem = `globalAlpha ${fmt(value)} is outside 0 to 1; a browser ignores the assignment (clamp it)`;
        break;
      case 'lineWidth':
        if (typeof value !== 'number' || !Number.isFinite(value)) problem = `lineWidth is ${describe(value)}, not a finite number`;
        else if (value <= 0) problem = `lineWidth ${fmt(value)} is not positive; a browser ignores the assignment and keeps the previous width`;
        break;
      case 'shadowBlur': case 'miterLimit':
        if (typeof value !== 'number' || !Number.isFinite(value)) problem = `${name} is ${describe(value)}, not a finite number`;
        else if (value < 0 || (name === 'miterLimit' && value === 0)) problem = `${name} ${fmt(value)} is out of range; a browser ignores the assignment`;
        break;
      case 'shadowOffsetX': case 'shadowOffsetY': case 'lineDashOffset':
        if (typeof value !== 'number' || !Number.isFinite(value)) problem = `${name} is ${describe(value)}, not a finite number`;
        break;
      case 'imageSmoothingEnabled':
        break;
      case 'letterSpacing': case 'wordSpacing':
        if (typeof value !== 'string' || !/^-?\d*\.?\d+(px|em|rem)$|^0$|^normal$/.test(value.trim())) problem = `${name} ${describe(value)} is not a length like "4px"`;
        break;
      case 'filter':
        if (typeof value !== 'string' || /nan|infinity|undefined|url\(/i.test(value)) problem = `filter ${describe(value)} is not a valid filter string`;
        break;
      default:
        if (ENUMS[name] && !ENUMS[name].includes(value)) problem = `${describe(value)} is not one of ${ENUMS[name].join(', ')}; a browser ignores the assignment`;
    }
    if (problem) { violate(index, text, problem); return; }
    state[name] = value;
  }

  const target = {};
  const ctx = new Proxy(target, {
    get(_, prop) {
      if (typeof prop === 'symbol') return undefined;
      if (prop === 'then' || prop === 'toJSON') return undefined;
      if (prop === 'canvas') return canvas;
      if (prop === '__standIn') return 'ctx';
      if (prop === 'lineDash') throw new Violation('ctx.lineDash is not part of the Canvas 2D API; use setLineDash() and getLineDash()');
      if (Object.prototype.hasOwnProperty.call(state, prop)) return state[prop];
      if (methods[prop] || passthrough.has(prop) || unsupported[prop]) {
        return (...args) => {
          const result = call(prop, args);
          return methods[prop] ? methods[prop](...args) : result;
        };
      }
      throw new Violation(`ctx.${prop} is not part of the Canvas 2D API that this film may use`);
    },
    set(_, prop, value) {
      if (typeof prop !== 'symbol' && Object.prototype.hasOwnProperty.call(state, prop) && prop !== 'matrix' && prop !== 'lineDash') {
        setProperty(prop, value);
        return true;
      }
      if (prop === 'canvas') throw new Violation('ctx.canvas is read-only');
      throw new Violation(`ctx.${String(prop)} = ${describe(value)}: ${String(prop)} is not a Canvas 2D property`);
    },
    has(_, prop) {
      return prop === 'canvas' || Object.prototype.hasOwnProperty.call(state, prop) || !!methods[prop] || passthrough.has(prop) || !!unsupported[prop];
    },
  });

  return {
    ctx,
    finish() {
      return {
        hash: hash.digest('hex'), calls, texts, layers, violations, callCount: callIndex, drawCalls,
        unbalancedSaves: stack.length,
      };
    },
  };
}

// ---------------------------------------------------------------------------------------------------------------
// Purity guard: Math.random and Date are not available while a frame or the film module is evaluated
// ---------------------------------------------------------------------------------------------------------------
const realRandom = Math.random;
const RealDate = globalThis.Date;
// Clocks, timers and the network: a frame is computed from t alone, at once, from nothing but the film's own code.
const FORBIDDEN_GLOBALS = {
  setTimeout: 'a timer (setTimeout) was started; the film must draw each frame at once from t, with no timers',
  setInterval: 'a timer (setInterval) was started; the film must draw each frame at once from t, with no timers',
  setImmediate: 'setImmediate() was called; the film must draw each frame at once from t, with no timers',
  requestAnimationFrame: 'requestAnimationFrame() was called; the player calls renderFrame for every frame, the film must not schedule its own',
  fetch: 'fetch() was called; the film may not use the network or load files',
  WebSocket: 'a WebSocket was opened; the film may not use the network',
  XMLHttpRequest: 'XMLHttpRequest was used; the film may not use the network',
};
function guardGlobals(context) {
  const saved = {};
  for (const [name, message] of Object.entries(FORBIDDEN_GLOBALS)) {
    saved[name] = Object.getOwnPropertyDescriptor(globalThis, name);
    Object.defineProperty(globalThis, name, { configurable: true, writable: true, value: function forbidden() { throw new Violation(`${message}${context}`); } });
  }
  const nowWas = Object.getOwnPropertyDescriptor(perf, 'now');
  Object.defineProperty(perf, 'now', { configurable: true, writable: true, value: () => { throw new Violation(`performance.now() was called; the film must be a pure function of t and may not read the clock${context}`); } });
  return () => {
    for (const [name, descriptor] of Object.entries(saved)) {
      if (descriptor) Object.defineProperty(globalThis, name, descriptor);
      else delete globalThis[name];
    }
    if (nowWas) Object.defineProperty(perf, 'now', nowWas);
    else delete perf.now;
  };
}
function guarded(fn) {
  Math.random = () => { throw new Violation('Math.random() was called; the film must be a pure function of t. Use a seeded generator of your own (for example mulberry32 with a fixed seed) instead'); };
  globalThis.Date = new Proxy(RealDate, {
    construct() { throw new Violation('new Date() was called; the film must be a pure function of t and may not read the clock'); },
    apply() { throw new Violation('Date() was called; the film must be a pure function of t and may not read the clock'); },
    get(target, prop) {
      if (prop === 'now') return () => { throw new Violation('Date.now() was called; the film must be a pure function of t and may not read the clock'); };
      return Reflect.get(target, prop);
    },
  });
  const restoreGlobals = guardGlobals('');
  try {
    return fn();
  } finally {
    Math.random = realRandom;
    globalThis.Date = RealDate;
    restoreGlobals();
  }
}

// Imports: the film runs in a browser from the workspace, so it may import only its own files with relative paths
// (no node: modules, no packages, no URLs). Read from the source of every .mjs/.js file under film/.
function importProblems() {
  const problems = [];
  const dir = join(ROOT, 'film');
  const files = [];
  (function walk(d) {
    for (const name of readdirSync(d)) {
      const p = join(d, name);
      if (statSync(p).isDirectory()) walk(p);
      else if (/\.(mjs|js)$/.test(name)) files.push(p);
    }
  })(dir);
  const pattern = /\bimport\s*(?:[\w*{}\s,$]+\s*from\s*)?\(?\s*(['"`])([^'"`]+)\1|\bexport\s+(?:\*|\{[^}]*\})\s*from\s*(['"`])([^'"`]+)\3/g;
  for (const file of files) {
    const source = readFileSync(file, 'utf8').replace(/\/\*[\s\S]*?\*\//g, '').replace(/(^|[^:])\/\/.*$/gm, '$1');
    for (const m of source.matchAll(pattern)) {
      const spec = m[2] ?? m[4];
      const inside = /^\.\.?\//.test(spec) && !relative(dir, resolve(dirname(file), spec)).startsWith('..');
      if (!inside) {
        problems.push(`${relative(ROOT, file).replace(/\\/g, '/')} imports "${spec}"; the film runs in a browser and may import only its own files under film/ (its scenes and the kit in film/kit/) with a relative path such as "./kit/index.mjs" (no node: modules, no packages, no URLs, nothing outside film/)`);
      }
    }
  }
  return problems;
}

// ---------------------------------------------------------------------------------------------------------------
// Analysis
// ---------------------------------------------------------------------------------------------------------------
function checkContract(mod) {
  const errors = [];
  const { meta, scenes, renderFrame } = mod;
  if (!meta || typeof meta !== 'object') errors.push('film/film.mjs does not export `meta` (an object: { title, width: 1280, height: 720, fps: 30, duration })');
  else {
    if (typeof meta.title !== 'string' || meta.title.trim() === '') errors.push(`meta.title is ${describe(meta.title)}; it must be a non-empty string`);
    if (meta.width !== WIDTH) errors.push(`meta.width is ${describe(meta.width)}; it must be ${WIDTH}`);
    if (meta.height !== HEIGHT) errors.push(`meta.height is ${describe(meta.height)}; it must be ${HEIGHT}`);
    if (meta.fps !== FPS) errors.push(`meta.fps is ${describe(meta.fps)}; it must be ${FPS}`);
    if (typeof meta.duration !== 'number' || !Number.isFinite(meta.duration)) errors.push(`meta.duration is ${describe(meta.duration)}; it must be a number of seconds`);
    else {
      if (meta.duration < MIN_DURATION || meta.duration > MAX_DURATION) errors.push(`meta.duration is ${meta.duration} seconds; it must be between ${MIN_DURATION} and ${MAX_DURATION}`);
      if (Math.abs(meta.duration * FPS - Math.round(meta.duration * FPS)) > 1e-9) errors.push(`meta.duration ${meta.duration} times ${FPS} fps is not a whole number of frames`);
    }
  }
  if (!Array.isArray(scenes)) errors.push('film/film.mjs does not export `scenes` (an array of { name, start, end })');
  else {
    if (scenes.length < MIN_SCENES || scenes.length > MAX_SCENES) errors.push(`there are ${scenes.length} scenes; the film needs ${MIN_SCENES} to ${MAX_SCENES}`);
    const names = new Set();
    scenes.forEach((s, i) => {
      const label = `scenes[${i}]`;
      if (!s || typeof s !== 'object') { errors.push(`${label} is ${describe(s)}, not { name, start, end }`); return; }
      if (typeof s.name !== 'string' || s.name.trim() === '') errors.push(`${label}.name is ${describe(s.name)}; it must be a non-empty string`);
      else if (names.has(s.name)) errors.push(`${label}.name "${s.name}" is used by an earlier scene; names must be unique`);
      else names.add(s.name);
      if (typeof s.start !== 'number' || !Number.isFinite(s.start)) errors.push(`${label}.start is ${describe(s.start)}; it must be a number of seconds`);
      if (typeof s.end !== 'number' || !Number.isFinite(s.end)) errors.push(`${label}.end is ${describe(s.end)}; it must be a number of seconds`);
      if (typeof s.start === 'number' && typeof s.end === 'number') {
        if (s.end - s.start < MIN_SCENE_SECONDS) errors.push(`${label} ("${s.name}") lasts ${fmt(s.end - s.start)} s; every scene must last at least ${MIN_SCENE_SECONDS} s`);
        if (i === 0 && s.start !== 0) errors.push(`scenes[0].start is ${s.start}; the first scene must start at 0`);
        if (i > 0 && scenes[i - 1] && typeof scenes[i - 1].end === 'number' && Math.abs(scenes[i - 1].end - s.start) > 1e-9) {
          errors.push(`${label}.start is ${s.start} but scenes[${i - 1}].end is ${scenes[i - 1].end}; scenes must follow each other without gaps or overlaps`);
        }
      }
    });
    const last = scenes[scenes.length - 1];
    if (meta && typeof meta.duration === 'number' && last && typeof last.end === 'number' && Math.abs(last.end - meta.duration) > 1e-9) {
      errors.push(`the last scene ends at ${last.end} but meta.duration is ${meta.duration}; the scenes must cover 0 to duration`);
    }
  }
  if (typeof renderFrame !== 'function') errors.push('film/film.mjs does not export `renderFrame(ctx, t)` as a function');
  return errors;
}

function sceneFrames(scenes, total) {
  return scenes.map((s) => {
    const first = Math.round(s.start * FPS);
    const last = Math.min(total, Math.round(s.end * FPS)) - 1;
    return { name: s.name, first, last };
  });
}

function where(frame, sceneList) {
  const scene = sceneList.find((s) => frame >= s.first && frame <= s.last);
  return `frame ${frame} (t=${fmt(frame / FPS)} s, scene "${scene ? scene.name : '?'}")`;
}

function renderOnce(renderFrame, frame, capture) {
  const rec = createRecorder({ capture });
  let error = null;
  try {
    const out = guarded(() => renderFrame(rec.ctx, frame / FPS));
    if (out && typeof out.then === 'function') {
      out.then(() => {}, () => {});
      error = 'renderFrame returned a Promise; it must draw synchronously and return nothing';
    }
  } catch (e) {
    error = e instanceof Violation || e instanceof BrowserError ? e.message : `${e && e.name ? e.name : 'Error'}: ${e && e.message ? e.message : String(e)}${firstStackLine(e)}`;
  }
  return { ...rec.finish(), error };
}

function firstStackLine(e) {
  const lines = String(e && e.stack || '').split('\n').slice(1).map((l) => l.trim()).filter((l) => /film[\\/]/.test(l));
  return lines.length ? ` (${lines[0].replace(/^at /, 'at ')})` : '';
}

async function analyse() {
  const result = { loadError: null, contract: [], meta: null, scenes: [], total: 0, frames: [], seconds: 0, purity: [], loaded: false };
  if (!existsSync(FILM)) {
    result.loadError = 'film/film.mjs does not exist yet. Create it as CONTRACT.md ("The contract") describes.';
    return result;
  }
  const imports = importProblems();
  if (imports.length) {
    result.loadError = imports.join('\n  ');
    return result;
  }
  let mod;
  const realRandomAtLoad = Math.random;
  const restoreGlobals = guardGlobals(' while film/film.mjs (or a module it imports) was loading');
  try {
    Math.random = () => { throw new Violation('Math.random() was called while film/film.mjs (or a module it imports) was loading; build particle fields and other variety with a seeded generator of your own'); };
    mod = await import(pathToFileURL(FILM).href);
  } catch (e) {
    result.loadError = `film/film.mjs could not be loaded: ${e && e.message ? e.message : String(e)}${firstStackLine(e)}`;
    return result;
  } finally {
    Math.random = realRandomAtLoad;
    restoreGlobals();
  }
  result.loaded = true;
  result.steps = mod.steps;
  result.contract = checkContract(mod);
  if (result.contract.length) return result;
  result.meta = mod.meta;
  result.total = Math.round(mod.meta.duration * FPS);
  result.scenes = sceneFrames(mod.scenes, result.total);
  result.budget = timeBudget(result.total);

  const started = realNow();
  for (let frame = 0; frame < result.total; frame++) {
    const r = renderOnce(mod.renderFrame, frame, false);
    result.frames.push({ frame, hash: r.hash, error: r.error, violations: r.violations, callCount: r.callCount, drawCalls: r.drawCalls, texts: r.texts, layers: r.layers, unbalancedSaves: r.unbalancedSaves });
    if ((realNow() - started) / 1000 > result.budget * 2) break;
  }
  result.seconds = (realNow() - started) / 1000;

  // Purity: frames rendered again, alone, twice and after a frame far away, must repeat their call sequence exactly.
  if (result.frames.length === result.total) {
    const sample = new Set();
    for (let f = 0; f < result.total; f += 37) sample.add(f);
    for (const s of result.scenes) { sample.add(s.first); sample.add(s.last); }
    sample.add(result.total - 1);
    for (const frame of [...sample].sort((a, b) => b - a)) {
      const original = result.frames[frame];
      if (original.error) continue;
      const other = (frame + Math.floor(result.total / 2)) % result.total;
      renderOnce(mod.renderFrame, other, false);
      const afterOther = renderOnce(mod.renderFrame, frame, false);
      const twice = renderOnce(mod.renderFrame, frame, false);
      for (const [label, again] of [[`rendered again after frame ${other}`, afterOther], ['rendered twice in a row', twice]]) {
        if (again.hash !== original.hash) {
          // Find the first call that differs, for the message.
          const a = renderSequenceFresh(mod.renderFrame, frame, result.total, frame === 0 ? 1 : frame - 1);
          const b = renderSequenceFresh(mod.renderFrame, frame, result.total, other);
          let i = 0;
          while (i < a.length && i < b.length && a[i] === b[i]) i++;
          result.purity.push(`${where(frame, result.scenes)} draws a different call sequence when ${label}` +
            (i < Math.max(a.length, b.length) ? `: call #${i + 1} was ${a[i] === undefined ? '(nothing)' : a[i]} after frame ${frame === 0 ? 1 : frame - 1} but ${b[i] === undefined ? '(nothing)' : b[i]} after frame ${other}` : '') +
            '. renderFrame must be a pure function of t: no state kept between calls, no clock, no unseeded randomness.');
          break;
        }
      }
      if (result.purity.length >= 3) break;
    }
  }
  return result;
}

function renderSequenceFresh(renderFrame, frame, total, before) {
  renderOnce(renderFrame, before, false);
  return renderOnce(renderFrame, frame, true).calls || [];
}

function sceneOf(frame, scenes) {
  return scenes.find((s) => frame >= s.first && frame <= s.last);
}

function failWith(lines, header) {
  const shown = lines.slice(0, 12);
  const more = lines.length > shown.length ? `\n  ... and ${lines.length - shown.length} more` : '';
  assert.fail(`${header}\n  ${shown.join('\n  ')}${more}`);
}

const A = await analyse();
const ready = A.loaded && A.contract.length === 0;
const notChecked = 'not checked: the contract test above fails first';

test('1. film/film.mjs loads and meets the contract of CONTRACT.md (meta, scenes, renderFrame)', () => {
  if (A.loadError) assert.fail(A.loadError);
  if (A.contract.length) failWith(A.contract, `film/film.mjs does not meet the contract (${A.contract.length} problem${A.contract.length === 1 ? '' : 's'}):`);
});

test('2. every frame renders without throwing and with valid Canvas 2D calls', () => {
  if (!ready) assert.fail(notChecked);
  const lines = [];
  const kinds = new Map();
  for (const f of A.frames) {
    const at = where(f.frame, A.scenes);
    if (f.error) {
      const key = `throw:${f.error}`;
      kinds.set(key, (kinds.get(key) || 0) + 1);
      if (kinds.get(key) === 1) lines.push(`${at} threw: ${f.error}`);
    }
    for (const v of f.violations) {
      const key = `${v.message.replace(/-?\d+(\.\d+)?/g, '#')}`;
      kinds.set(key, (kinds.get(key) || 0) + 1);
      if (kinds.get(key) === 1) lines.push(`${at}: call #${v.index} ${v.call}: ${v.message}`);
    }
    if (!f.error && f.unbalancedSaves > 0) {
      const key = 'saves';
      kinds.set(key, (kinds.get(key) || 0) + 1);
      if (kinds.get(key) === 1) lines.push(`${at} ends with ${f.unbalancedSaves} save() not matched by restore(); every save() needs its restore() within the frame`);
    }
  }
  const total = [...kinds.values()].reduce((a, b) => a + b, 0);
  if (lines.length) failWith(lines, `${total} problem${total === 1 ? '' : 's'} in ${A.frames.length} frames (the first of each kind is shown, with the call number within its frame):`);
});

test(`3. every frame makes at least ${MIN_DRAW_CALLS} drawing calls (fill, stroke, fillRect, strokeRect, fillText, strokeText)`, () => {
  if (!ready) assert.fail(notChecked);
  const thin = A.frames.filter((f) => !f.error && f.drawCalls < MIN_DRAW_CALLS);
  if (thin.length) {
    failWith(thin.slice(0, 5).map((f) => `${where(f.frame, A.scenes)} makes ${f.drawCalls} drawing call${f.drawCalls === 1 ? '' : 's'}`),
      `${thin.length} frame${thin.length === 1 ? '' : 's'} draw${thin.length === 1 ? 's' : ''} fewer than ${MIN_DRAW_CALLS} things; every frame must draw a complete picture:`);
  }
});

test('4. every scene moves, and every scene starts and ends differently from its neighbours', () => {
  if (!ready) assert.fail(notChecked);
  const lines = [];
  A.scenes.forEach((s, i) => {
    const hashes = A.frames.slice(s.first, s.last + 1).map((f) => f.hash);
    if (new Set(hashes).size === 1) lines.push(`scene "${s.name}" (frames ${s.first} to ${s.last}): all ${hashes.length} frames are identical; nothing moves`);
    if (i > 0) {
      const p = A.scenes[i - 1];
      if (A.frames[s.first].hash === A.frames[p.first].hash) lines.push(`scene "${s.name}" starts (frame ${s.first}) exactly as scene "${p.name}" starts (frame ${p.first}); a new scene must change the picture`);
      if (A.frames[s.last].hash === A.frames[p.last].hash) lines.push(`scene "${s.name}" ends (frame ${s.last}) exactly as scene "${p.name}" ends (frame ${p.last}); a new scene must change the picture`);
    }
  });
  if (lines.length) failWith(lines, 'scenes without motion or without change:');
});

test('5. renderFrame(ctx, t) is a pure function of t', () => {
  if (!ready) assert.fail(notChecked);
  if (A.frames.length < A.total) assert.fail(`not checked: the film did not finish within the time budget (see test 6)`);
  if (A.purity.length) failWith(A.purity, 'renderFrame is not a pure function of t:');
});

test(`6. the whole film runs through the recorder within its time budget (${fmt(BUDGET_MS_PER_FRAME)} ms per frame, at least ${MIN_BUDGET_SECONDS} s)`, () => {
  if (!ready) assert.fail(notChecked);
  if (A.frames.length < A.total) assert.fail(`only ${A.frames.length} of ${A.total} frames were rendered in ${fmt(A.seconds)} s before the run was stopped; the budget is ${fmt(A.budget)} s for all frames`);
  if (A.seconds > A.budget) assert.fail(`the ${A.total} frames took ${fmt(A.seconds)} s; the budget is ${fmt(A.budget)} s. Draw fewer things per frame (the summary shows calls per frame)`);
});

// ---------------------------------------------------------------------------------------------------------------
// Text a viewer reads
// ---------------------------------------------------------------------------------------------------------------
const letters = (s) => (s.match(/[A-Za-zÀ-ɏ]/g) || []).length;
const words = (s) => s.trim().split(/\s+/).filter(Boolean).length;
const outsideSafe = (b) => b.x0 < SAFE || b.y0 < SAFE || b.x1 > WIDTH - SAFE || b.y1 > HEIGHT - SAFE;
const boxText = (b) => `x ${Math.round(b.x0)}-${Math.round(b.x1)}, y ${Math.round(b.y0)}-${Math.round(b.y1)}`;

function textTimeline() {
  // For every distinct string: per frame, the draws of it that are on screen (opacity at least VISIBLE_ALPHA).
  const byText = new Map();
  for (const f of A.frames) {
    for (const tx of f.texts) {
      if (tx.alpha < VISIBLE_ALPHA) continue;
      if (!byText.has(tx.text)) byText.set(tx.text, new Map());
      const frames = byText.get(tx.text);
      if (!frames.has(f.frame)) frames.set(f.frame, []);
      frames.get(f.frame).push(tx);
    }
  }
  return byText;
}
function runs(frameNumbers) {
  const sorted = [...frameNumbers].sort((a, b) => a - b);
  const out = [];
  for (const n of sorted) {
    const last = out[out.length - 1];
    if (last && n === last.end + 1) last.end = n;
    else out.push({ start: n, end: n });
  }
  return out;
}

test(`7. text that stays on screen stays inside the safe area (${SAFE} px from every edge)`, () => {
  if (!ready) assert.fail(notChecked);
  const lines = [];
  for (const [text, frames] of textTimeline()) {
    const outside = [...frames].filter(([, draws]) => draws.some(outsideSafe)).map(([n]) => n);
    const long = runs(outside).find((r) => r.end - r.start + 1 >= HELD_FRAMES);
    if (long) {
      const box = frames.get(long.start).find(outsideSafe);
      lines.push(`text "${text}" is outside the safe area from ${where(long.start, A.scenes)} for ${long.end - long.start + 1} frames (box ${boxText(box)}; the safe area is x ${SAFE}-${WIDTH - SAFE}, y ${SAFE}-${HEIGHT - SAFE})`);
    }
  }
  if (lines.length) failWith(lines, `text held near or past the edge of the frame (more than ${HELD_FRAMES - 1} frames in a row); move it inside, or let it pass the edge faster:`);
});

test(`8. every text with words stays on screen long enough to read (${MIN_READ_SECONDS} s, and 1 s per ${WORDS_PER_SECOND} words)`, () => {
  if (!ready) assert.fail(notChecked);
  const timeline = textTimeline();
  const all = [...timeline.keys()];
  // Texts that differ only in their numbers ("step 1 of 4", "step 2 of 4"; "low = 0", "low = 5") are one label whose
  // value changes: the label must stay long enough, each value need not.
  const groups = new Map();
  for (const [text, frames] of timeline) {
    if (letters(text) < 3) continue;                                         // numbers, single letters, symbols
    if (all.some((other) => other.length > text.length && other.startsWith(text))) continue;   // a typewriter's steps
    const shape = text.replace(/\d+([.,]\d+)?/g, '#');
    if (!groups.has(shape)) groups.set(shape, { texts: [], frames: new Set() });
    const g = groups.get(shape);
    g.texts.push(text);
    for (const n of frames.keys()) g.frames.add(n);
  }
  const lines = [];
  for (const g of groups.values()) {
    const text = g.texts[0];
    const need = Math.round(Math.max(MIN_READ_SECONDS, words(text) / WORDS_PER_SECOND) * FPS);
    const longest = runs(g.frames).reduce((best, r) => (r.end - r.start + 1 > best.end - best.start + 1 ? r : best));
    const got = longest.end - longest.start + 1;
    const similar = g.texts.length > 1 ? ` and ${g.texts.length - 1} like it that differ only in numbers` : '';
    if (got < need) lines.push(`text "${text}"${similar} (${words(text)} word${words(text) === 1 ? '' : 's'}) is readable for at most ${got} frames (${fmt(got / FPS)} s, from ${where(longest.start, A.scenes)}); it needs ${need} frames (${fmt(need / FPS)} s)`);
  }
  if (lines.length) failWith(lines, 'text that is gone before it can be read (it counts as on screen while its opacity is 0.5 or more):');
});

test(`9. no text flashes (appears more than ${MAX_FLASHES} times within one second)`, () => {
  if (!ready) assert.fail(notChecked);
  const lines = [];
  for (const [text, frames] of textTimeline()) {
    const appears = runs(frames.keys()).map((r) => r.start);
    for (let i = 0; i + MAX_FLASHES < appears.length; i++) {
      if (appears[i + MAX_FLASHES] - appears[i] < FLASH_WINDOW) {
        lines.push(`text "${text}" appears ${MAX_FLASHES + 1} times between ${where(appears[i], A.scenes)} and frame ${appears[i + MAX_FLASHES]}; flashing faster than ${MAX_FLASHES} times a second is hard to watch`);
        break;
      }
    }
  }
  if (lines.length) failWith(lines, 'flashing text:');
});

test('10. no text sits on top of or against other text', () => {
  if (!ready) assert.fail(notChecked);
  const lines = [];
  const open = new Map();   // pair -> { start, last, a, b }
  const reported = new Set();
  const STRONG = 0.6;       // both drawn this clearly: a cross-fade's two halves do not count
  for (const f of A.frames) {
    const draws = f.texts.filter((tx) => tx.alpha > STRONG);
    for (let i = 0; i < draws.length; i++) {
      for (let j = i + 1; j < draws.length; j++) {
        const a = draws[i], b = draws[j];
        if (a.text === b.text || a.text.includes(b.text) || b.text.includes(a.text)) continue;   // outlines, highlighted words
        const w = Math.min(a.x1, b.x1) - Math.max(a.x0, b.x0);
        const h = Math.min(a.y1, b.y1) - Math.max(a.y0, b.y0);
        if (w <= 0) continue;
        let kind;
        if (h > 0) {
          const smaller = Math.min((a.x1 - a.x0) * (a.y1 - a.y0), (b.x1 - b.x0) * (b.y1 - b.y0));
          if (smaller <= 0 || (w * h) / smaller < OVERLAP_SHARE) continue;
          kind = 'cover each other';
        } else {
          // One above the other, sharing columns: the gap between the boxes must be a fifth of the smaller size.
          const need = TOO_CLOSE * Math.min(a.size, b.size);
          if (-h >= need) continue;
          kind = `are ${Math.round(-h)} px apart, one above the other; they need ${Math.ceil(need)} px (a fifth of the smaller text's size)`;
        }
        const key = [a.text, b.text].sort().join('\u0000');
        const run = open.get(key);
        if (run && run.last === f.frame - 1) run.last = f.frame;
        else open.set(key, { start: f.frame, last: f.frame, a, b, kind });
        const r = open.get(key);
        if (r.last - r.start + 1 >= OVERLAP_FRAMES && !reported.has(key)) {
          reported.add(key);
          lines.push(`from ${where(r.start, A.scenes)}: text "${r.a.text}" (box ${boxText(r.a)}) and text "${r.b.text}" (box ${boxText(r.b)}) ${r.kind}`);
        }
      }
    }
  }
  if (lines.length) failWith(lines, `texts drawn on top of or against each other for ${OVERLAP_FRAMES} frames or more (boxes are estimated from the font size; give each text its own place, or use the kit's headingLines):`);
});

// ---------------------------------------------------------------------------------------------------------------
// Steps: a film that shows a process exports the list of states its code computed (the kit's steps() makes it)
// ---------------------------------------------------------------------------------------------------------------
const MIN_STEP_FRAMES = 45;        // every state's heading is on screen this long (1.5 s) ...
const STEP_EDGE_FRAMES = 9;        // ... and in its middle (all but this many frames at each end) no other state's text
const ANCHOR_TOLERANCE = 10;       // a pointer's label within this many px of where the state puts it
const COUNT_WORDS = ['steps?', 'checks?', 'comparisons?', 'moves?', 'rounds?', 'passes', 'pass', 'iterations?', 'tries', 'try', 'guesses', 'guess', 'hops?', 'swaps?', 'calls?', 'lookups?', 'requests?'];

function stepsProblems() {
  const list = A.steps === undefined ? [] : Array.isArray(A.steps) ? A.steps : [A.steps];
  const problems = [];
  const notes = [];
  list.forEach((m, k) => {
    const name = list.length > 1 ? `steps[${k}]` : 'steps';
    if (!m || !Array.isArray(m.states) || m.states.length === 0 || m.states.some((s) => !s || !Array.isArray(s.texts) || !s.texts.length || s.texts.some((x) => typeof x !== 'string' || !x.trim()))) {
      problems.push(`the export \`${name}\` is not a list of states with their texts; make it with the kit: \`export const steps = track.manifest\` (see KIT.md, "Steps")`);
      return;
    }
    const scene = m.scene ? A.scenes.find((s) => s.name === m.scene) : null;
    if (m.scene && !scene) { problems.push(`${name}.scene is "${m.scene}", which is not a scene of the film`); return; }
    const first = scene ? scene.first : 0;
    const last = scene ? scene.last : A.total - 1;
    const where = scene ? `scene "${scene.name}"` : 'the film';
    // Frames (within the range) where each string is on screen, with its draws.
    const shown = new Map();
    for (let f = first; f <= last; f++) {
      for (const tx of A.frames[f].texts) {
        if (tx.alpha < VISIBLE_ALPHA) continue;
        if (!shown.has(tx.text)) shown.set(tx.text, new Map());
        const m2 = shown.get(tx.text);
        if (!m2.has(f)) m2.set(f, []);
        m2.get(f).push(tx);
      }
    }
    const longest = (text) => {
      const frames = shown.get(text);
      if (!frames) return null;
      return runs(frames.keys()).reduce((best, r) => (!best || r.end - r.start > best.end - best.start ? r : best), null);
    };
    const settle = Number.isFinite(m.settle) ? m.settle : 0;
    const count = m.states.length;
    const owners = new Map();   // text -> states that show it
    m.states.forEach((s, i) => s.texts.forEach((x) => owners.set(x, [...(owners.get(x) || []), i])));
    let previousStart = -1;
    m.states.forEach((s, i) => {
      const label = `state ${i + 1} of ${count} ("${s.texts.join('" / "')}")`;
      const heading = typeof s.heading === 'string' && s.texts.includes(s.heading) ? s.heading : s.texts[0];
      const run = longest(heading);
      if (!run) { problems.push(`${label} is never on screen in ${where}: its text "${heading}" is not shown. Every state the film's code computed must be shown, from the list, in order`); return; }
      const frames = run.end - run.start + 1;
      if (frames < MIN_STEP_FRAMES) problems.push(`${label} is on screen for only ${frames} frames (from frame ${run.start}); each state needs ${MIN_STEP_FRAMES} frames (${fmt(MIN_STEP_FRAMES / FPS)} s)`);
      if (run.start <= previousStart) problems.push(`${label} first holds the screen at frame ${run.start}, not after state ${i} (frame ${previousStart}); show the states in the order the code computed them`);
      previousStart = Math.max(previousStart, run.start);
      for (const x of s.texts) {
        const seen = shown.get(x);
        if (!seen || ![...seen.keys()].some((f) => f >= run.start && f <= run.end)) problems.push(`${label}: its text "${x}" is not on screen while the state is (frames ${run.start}-${run.end})`);
      }
      // No text that belongs only to another state while this one holds the screen.
      for (let f = run.start + STEP_EDGE_FRAMES; f <= run.end - STEP_EDGE_FRAMES; f++) {
        const stale = A.frames[f].texts.find((tx) => tx.alpha >= VISIBLE_ALPHA && owners.has(tx.text) && !s.texts.includes(tx.text));
        if (stale) {
          const of = owners.get(stale.text).map((j) => j + 1).join(', ');
          problems.push(`${label} holds the screen from frame ${run.start}, but at frame ${f} the text "${stale.text}" of state ${of} is still on screen; take each state's text from that state`);
          break;
        }
      }
      // Pointers and other anchored labels sit where this state puts them, once they have moved there.
      for (const an of Array.isArray(s.anchors) ? s.anchors : []) {
        for (let f = run.start + settle; f <= run.end - 3; f++) {
          const draws = A.frames[f].texts.filter((tx) => tx.text === an.text && tx.alpha >= VISIBLE_ALPHA);
          const ok = draws.some((tx) => Math.abs((tx.x0 + tx.x1) / 2 - an.x) <= ANCHOR_TOLERANCE && (an.y === undefined || Math.abs((tx.y0 + tx.y1) / 2 - an.y) <= ANCHOR_TOLERANCE));
          if (!ok) {
            const at = draws.length ? `at x ${draws.map((tx) => Math.round((tx.x0 + tx.x1) / 2)).join(', ')}` : 'not on screen';
            problems.push(`${label}: at frame ${f} the label "${an.text}" is ${at}; this state puts it at x ${Math.round(an.x)}${an.y === undefined ? '' : `, y ${Math.round(an.y)}`}. Draw pointers from the state on screen (track.pointers(t)), not from a later or earlier one`);
            break;
          }
        }
      }
    });
    // A count in words ("found in 3 checks") must be the number of states, from the steps' scene to the next one's.
    const nextScene = list.slice(k + 1).map((o) => o && A.scenes.find((s) => s.name === o.scene)).find(Boolean);
    const until = nextScene ? nextScene.first - 1 : A.total - 1;
    const words = Array.isArray(m.countWords) && m.countWords.length ? m.countWords.map((w) => w.replace(/[^\w ]/g, '')) : COUNT_WORDS;
    const pattern = new RegExp(`(\\d+)\\s+(?:${words.join('|')})\\b`, 'i');
    const wrong = new Set();
    for (let f = first; f <= until; f++) {
      for (const tx of A.frames[f].texts) {
        if (tx.alpha < VISIBLE_ALPHA || wrong.has(tx.text)) continue;
        const c = pattern.exec(tx.text);
        if (c && Number(c[1]) !== count) {
          wrong.add(tx.text);
          problems.push(`text "${tx.text}" (from frame ${f}) counts ${c[1]}, but the steps list has ${count} states; write the count from the list (track.count)`);
        }
      }
    }
    notes.push(`${name}: ${count} states in ${where}`);
  });
  return { problems, notes, exported: list.length > 0 };
}

test(`11. a film's steps are all shown, in order, ${MIN_STEP_FRAMES} frames each, with their own texts and pointers, and counted right`, (t) => {
  if (!ready) assert.fail(notChecked);
  const r = stepsProblems();
  if (!r.exported) { t.diagnostic('the film exports no `steps`; a film that shows a process (an algorithm, a protocol, a pipeline) must (KIT.md, "Steps")'); return; }
  for (const n of r.notes) t.diagnostic(n);
  if (r.problems.length) failWith(r.problems, 'the steps the film computed are not what it shows:');
});

// ---------------------------------------------------------------------------------------------------------------
// The look, measured: balance, contrast, nothing laid over text, captions that say something new
// ---------------------------------------------------------------------------------------------------------------
const LOOK_HELD = 30;              // a fault counts when it lasts this many frames in a row (1 s), so transitions pass
const LAYOUT_HELD = 45;            // a layout fault counts when the same layout is held this long (1.5 s), so build-ups pass
const LAYOUT_STEP = 12;            // "the same layout": the content's edges within 12 px
const OFF_CENTRE_X = 0.08;         // the content's middle at most 8 % of the width from the frame's middle ...
const OFF_CENTRE_Y = 0.08;         // ... and 8 % of the height (58 px)
const MAX_BAND = 0.22;             // no empty band across the content taller than 22 % of the height (158 px)
const SMALL_SHAPE = 0.001 * WIDTH * HEIGHT;   // a shape this small within 100 px of an edge (a corner mark) is a frame, not content
const MIN_CONTRAST = 3;            // text (22 px and up) against what is behind it; 4.5 for smaller text
const MIN_CONTRAST_SMALL = 4.5;
const FULL_STRENGTH = 0.9;         // only text drawn at this opacity or more is meant to be read at full contrast
const OVER_ALPHA = 0.05;           // a shape at least this opaque drawn over a text, after it, tints it

function rgbOf(value) {
  if (typeof value !== 'string') return null;
  const s = value.trim().toLowerCase();
  let m = s.match(/^#([0-9a-f]+)$/);
  if (m) {
    let h = m[1];
    if (h.length === 3 || h.length === 4) h = h.split('').map((c) => c + c).join('');
    if (h.length !== 6 && h.length !== 8) return null;
    return [0, 2, 4].map((i) => parseInt(h.slice(i, i + 2), 16));
  }
  m = s.match(/^rgba?\(([^)]*)\)$/);
  if (m) {
    const p = m[1].split(/[\s,/]+/).filter(Boolean).slice(0, 3).map((v) => (v.endsWith('%') ? parseFloat(v) * 2.55 : parseFloat(v)));
    return p.length === 3 && p.every(Number.isFinite) ? p : null;
  }
  m = s.match(/^hsla?\(([^)]*)\)$/);
  if (m) {
    const [h, sat, l] = m[1].split(/[\s,/]+/).filter(Boolean).slice(0, 3).map(parseFloat);
    if (![h, sat, l].every(Number.isFinite)) return null;
    const S = sat / 100, L = l / 100;
    const k = (n) => (n + h / 30) % 12;
    const a = S * Math.min(L, 1 - L);
    return [0, 8, 4].map((n) => 255 * (L - a * Math.max(-1, Math.min(k(n) - 3, 9 - k(n), 1))));
  }
  return { white: [255, 255, 255], black: [0, 0, 0] }[s] ?? null;
}
const mix = (base, top, a) => base.map((v, i) => v + (top[i] - v) * a);
function luminance(c) {
  const [r, g, b] = c.map((v) => { const x = v / 255; return x <= 0.03928 ? x / 12.92 : Math.pow((x + 0.055) / 1.055, 2.4); });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}
const contrastOf = (a, b) => { const [x, y] = [luminance(a), luminance(b)].sort((p, q) => q - p); return (x + 0.05) / (y + 0.05); };
const isFull = (l) => l.x1 - l.x0 >= 0.9 * WIDTH || l.y1 - l.y0 >= 0.9 * HEIGHT;
const contains = (outer, inner) => outer.x0 <= inner.x0 + 1 && outer.y0 <= inner.y0 + 1 && outer.x1 >= inner.x1 - 1 && outer.y1 >= inner.y1 - 1;
const STOP = new Set('a an the of in on at to is are and or for by with from it its this that each per as be so then than into'.split(' '));
const tokens = (s) => (s.toLowerCase().replace(/^\s*\d+[.)]\s+/, '').match(/\d+(?:[.,]\d+)?|[a-zà-ɏ]+/g) || []).filter((w) => !STOP.has(w));

// What one frame looks like, measured: the content's box, the empty bands across it, and per text its contrast,
// what lies over it, and whether it only repeats other text on screen.
function look(f) {
  const items = [];
  const inner = (l) => l.x1 > SAFE && l.x0 < WIDTH - SAFE && l.y1 > SAFE && l.y0 < HEIGHT - SAFE;   // not an edge strip
  const corner = (l) => (l.x1 - l.x0) * (l.y1 - l.y0) < SMALL_SHAPE && (l.x0 < 100 || l.x1 > WIDTH - 100 || l.y0 < 100 || l.y1 > HEIGHT - 100);
  f.layers.forEach((l, i) => {
    if (l.kind === 'text') { if (l.ref.alpha >= VISIBLE_ALPHA) items.push({ ...l, i }); }
    else if (l.alpha >= 0.1 && !isFull(l) && inner(l) && !corner(l)) items.push({ ...l, i });
  });
  const solid = (u) => u.kind === 'fill' && u.color && (u.parts ?? 1) <= 1;
  const out = { box: null, band: null, contrast: [], over: [], repeats: [] };
  if (!items.length) return out;
  out.box = items.reduce((b, l) => ({ x0: Math.min(b.x0, l.x0), y0: Math.min(b.y0, l.y0), x1: Math.max(b.x1, l.x1), y1: Math.max(b.y1, l.y1) }), { x0: Infinity, y0: Infinity, x1: -Infinity, y1: -Infinity });
  const spans = items.map((l) => [l.y0, l.y1]).sort((a, b) => a[0] - b[0]);
  let reach = spans[0][1];
  for (const [y0, y1] of spans.slice(1)) {
    if (y0 > reach && (!out.band || y0 - reach > out.band.h)) out.band = { y0: reach, y1: y0, h: y0 - reach };
    reach = Math.max(reach, y1);
  }
  const visibleTexts = f.layers.filter((l) => l.kind === 'text' && l.ref.alpha >= VISIBLE_ALPHA);
  const near = (a, b) => Math.abs(a.x0 - b.x0) < 4 && Math.abs(a.y0 - b.y0) < 4;
  f.layers.forEach((l, i) => {
    if (l.kind !== 'text' || l.ref.alpha < VISIBLE_ALPHA) return;
    const tx = l.ref;
    // The same text drawn again on top of itself (to restyle it) is judged by its top copy.
    if (f.layers.slice(i + 1).some((u) => u.kind === 'text' && u.ref.text === tx.text && near(u, l) && u.ref.alpha >= VISIBLE_ALPHA)) return;
    // Contrast: the text's colour and the colour behind it, both through every fill drawn over them.
    const ink = rgbOf(tx.color);
    if (ink && tx.own >= FULL_STRENGTH && tx.alpha >= FULL_STRENGTH) {
      let bg = [0, 0, 0];
      for (let j = 0; j < i; j++) {
        const u = f.layers[j];
        if (solid(u) && contains(u, l)) { const c = rgbOf(u.color); if (c) bg = mix(bg, c, u.alpha); }
      }
      let fg = mix(bg, ink, tx.own);
      for (let j = i + 1; j < f.layers.length; j++) {
        const u = f.layers[j];
        if (solid(u) && contains(u, l)) { const c = rgbOf(u.color); if (c) { bg = mix(bg, c, u.alpha); fg = mix(fg, c, u.alpha); } }
      }
      const ratio = contrastOf(fg, bg);
      const need = tx.size >= 22 ? MIN_CONTRAST : MIN_CONTRAST_SMALL;
      if (ratio < need) out.contrast.push({ text: tx.text, ratio, need });
    }
    // A shape filled over the text after it (not a whole-frame transition).
    const over = f.layers.slice(i + 1).find((u) => solid(u) && !isFull(u) && u.alpha >= OVER_ALPHA && contains(u, l));
    if (over) out.over.push({ text: tx.text, alpha: over.alpha });
    // A caption (body or label size, three words or more) whose words are all in other text on screen.
    const own = tokens(tx.text);
    if (tx.size < 40 && own.length >= 3) {
      const others = new Set(visibleTexts.filter((o) => o.ref.text !== tx.text).flatMap((o) => tokens(o.ref.text)));
      if (own.every((w) => others.has(w))) out.repeats.push({ text: tx.text });
    }
  });
  return out;
}

// Faults that last LOOK_HELD frames in a row, the first of each key: [{ key, start, end, detail }].
function heldFaults(perFrame, held = LOOK_HELD) {
  const open = new Map();
  const found = [];
  const reported = new Set();
  perFrame.forEach((faults, frame) => {
    for (const [key, detail, kind = key] of faults) {
      const run = open.get(key);
      if (run && run.end === frame - 1) { run.end = frame; } else open.set(key, { key, start: frame, end: frame, detail });
      const r = open.get(key);
      if (r.end - r.start + 1 >= held && !reported.has(kind)) { reported.add(kind); found.push(r); }   // r.end keeps growing
    }
  });
  return found;
}

let LOOKS = null;
const looks = () => (LOOKS ??= A.frames.map(look));

test(`12. the picture is balanced: the content's middle near the frame's middle, no empty band over ${MAX_BAND * 100} % of the height`, () => {
  if (!ready) assert.fail(notChecked);
  const per = looks().map((L) => {
    const faults = [];
    if (!L.box) return faults;
    const q = (v) => Math.round(v / LAYOUT_STEP);
    const same = `${q(L.box.x0)},${q(L.box.y0)},${q(L.box.x1)},${q(L.box.y1)}`;   // a fault holds while the layout does
    const mx = (L.box.x0 + L.box.x1) / 2, my = (L.box.y0 + L.box.y1) / 2;
    if (Math.abs(mx - WIDTH / 2) > OFF_CENTRE_X * WIDTH) faults.push([`x:${same}`, `the content (x ${Math.round(L.box.x0)}-${Math.round(L.box.x1)}) has its middle at x ${Math.round(mx)}, ${Math.round(Math.abs(mx - WIDTH / 2))} px ${mx < WIDTH / 2 ? 'left' : 'right'} of the frame's middle (at most ${Math.round(OFF_CENTRE_X * WIDTH)})`, 'x']);
    if (Math.abs(my - HEIGHT / 2) > OFF_CENTRE_Y * HEIGHT) faults.push([`y:${same}`, `the content (y ${Math.round(L.box.y0)}-${Math.round(L.box.y1)}) has its middle at y ${Math.round(my)}, ${Math.round(Math.abs(my - HEIGHT / 2))} px ${my < HEIGHT / 2 ? 'above' : 'below'} the frame's middle (at most ${Math.round(OFF_CENTRE_Y * HEIGHT)}); centre the block (KIT.md: column)`, 'y']);
    if (L.band && L.band.h > MAX_BAND * HEIGHT) faults.push([`band:${q(L.band.y0)},${q(L.band.y1)}`, `nothing is drawn from y ${Math.round(L.band.y0)} to ${Math.round(L.band.y1)} (${Math.round(L.band.h)} px, ${Math.round((100 * L.band.h) / HEIGHT)} % of the height) between parts of the content; close the gap or fill it with something that belongs there`, 'band']);
    return faults;
  });
  const lines = [];
  for (const s of A.scenes) {
    for (const r of heldFaults(per.slice(s.first, s.last + 1), LAYOUT_HELD)) lines.push(`${where(s.first + r.start, A.scenes)} to frame ${s.first + r.end}: ${r.detail}`);
  }
  if (lines.length) failWith(lines, 'layouts held unbalanced for 1.5 s or more (content = every text and shape on screen except the background):');
});

test(`13. text stands out from what is behind it (contrast ${MIN_CONTRAST}:1, ${MIN_CONTRAST_SMALL}:1 under 22 px) and no shape is drawn over it`, () => {
  if (!ready) assert.fail(notChecked);
  const per = looks().map((L) => [
    ...L.contrast.map((c) => [`c:${c.text}`, `text "${c.text}" has a contrast of ${fmt(Math.round(c.ratio * 100) / 100)}:1 against what is behind it; it needs ${c.need}:1 (use the palette's text colour on its surfaces, or let the kit choose: readable())`]),
    ...L.over.map((o) => [`o:${o.text}`, `text "${o.text}" has a shape filled over it after it was drawn (opacity ${fmt(Math.round(o.alpha * 100) / 100)}), which tints it; draw highlights and panels first, then the text`]),
  ]);
  const lines = [];
  for (const s of A.scenes) {
    for (const r of heldFaults(per.slice(s.first, s.last + 1))) lines.push(`${where(s.first + r.start, A.scenes)} to frame ${s.first + r.end}: ${r.detail}`);
  }
  if (lines.length) failWith(lines, 'text that is hard to read for a second or more (text drawn fainter on purpose, below 0.9 opacity, is not checked):');
});

test('14. no caption only repeats words that are already on screen', () => {
  if (!ready) assert.fail(notChecked);
  const per = looks().map((L) => L.repeats.map((r) => [`r:${r.text}`, `the caption "${r.text}" only repeats words already on screen; say what the viewer cannot see (why, what it does, what changes), or leave it out`]));
  const lines = [];
  for (const s of A.scenes) {
    for (const r of heldFaults(per.slice(s.first, s.last + 1))) lines.push(`${where(s.first + r.start, A.scenes)} to frame ${s.first + r.end}: ${r.detail}`);
  }
  if (lines.length) failWith(lines, 'captions that add nothing (body or label size, three words or more, every word also in other text on screen):');
});

test('15. summary (always passes; read it, it is the only view of the film you get here)', (t) => {
  const out = [];
  if (!ready) {
    out.push('no summary: the film did not load or does not meet the contract');
  } else {
    out.push(`"${A.meta.title}": ${A.total} frames, ${A.scenes.length} scenes, ${fmt(A.seconds)} s through the recorder (${fmt(A.seconds * 1000 / Math.max(1, A.frames.length))} ms per frame)`);
    for (const s of A.scenes) {
      const frames = A.frames.slice(s.first, s.last + 1);
      const calls = frames.map((f) => f.callCount);
      const draws = frames.map((f) => f.drawCalls);
      const distinct = new Set(frames.map((f) => f.hash)).size;
      const errors = frames.filter((f) => f.error || f.violations.length).length;
      out.push(`scene "${s.name}" ${fmt(s.first / FPS)}-${fmt((s.last + 1) / FPS)} s (frames ${s.first}-${s.last}): ` +
        `calls per frame ${Math.min(...calls)}-${Math.max(...calls)} (mean ${Math.round(calls.reduce((a, b) => a + b, 0) / calls.length)}), ` +
        `drawing calls ${Math.min(...draws)}-${Math.max(...draws)}, distinct frames ${distinct} of ${frames.length}` +
        (errors ? `, frames with problems ${errors}` : ''));
      const held = Math.max(s.first, s.last - 15);
      const L = A.frames.length === A.total ? looks()[held] : null;
      if (L && L.box) {
        out.push(`    layout at frame ${held}: content x ${Math.round(L.box.x0)}-${Math.round(L.box.x1)}, y ${Math.round(L.box.y0)}-${Math.round(L.box.y1)} (middle at ${Math.round(((L.box.x0 + L.box.x1) / 2 / WIDTH) * 100)} % of the width, ${Math.round(((L.box.y0 + L.box.y1) / 2 / HEIGHT) * 100)} % of the height), largest empty band ${L.band ? Math.round(L.band.h) : 0} px`);
      }
      const seen = new Map();
      for (const f of frames) {
        for (const tx of f.texts) {
          if (!seen.has(tx.text)) seen.set(tx.text, { ...tx, frame: f.frame, count: 0 });
          seen.get(tx.text).count += 1;
        }
      }
      const listed = [...seen.values()].slice(0, 10);
      for (const tx of listed) {
        out.push(`    text "${tx.text.length > 50 ? tx.text.slice(0, 47) + '...' : tx.text}" ~${Math.round(tx.size)}px, first at frame ${tx.frame}, box x ${Math.round(tx.x0)}-${Math.round(tx.x1)}, y ${Math.round(tx.y0)}-${Math.round(tx.y1)}, in ${tx.count} draw calls`);
      }
      if (seen.size > listed.length) out.push(`    ... and ${seen.size - listed.length} more distinct texts`);
    }
  }
  for (const line of out) t.diagnostic(line);
});
