// The page checker. No dependencies, no browser: it reads the files of a folder of pages and checks what a program can
// check without seeing the page. Every failure says where (file:line) and what to change.
//
//   npm test                          checks the folder site
//   node test/page.test.mjs web       checks the folder web   (or: $env:PAGES='web'; npm test)
//
// It cannot see layout, overlap or balance: look at the page with look.html for that.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { basename, dirname, extname, join, relative, resolve, sep } from 'node:path';

const FOLDER = resolve(process.argv[2] && !process.argv[2].startsWith('-') ? process.argv[2] : process.env.PAGES || 'site');
const CWD = process.cwd();
const show = (file) => relative(CWD, file).split(sep).join('/') || file;
const MAX_INLINE_STYLES = 5;

// ---------------------------------------------------------------- files
function walk(dir, out = []) {
  for (const name of readdirSync(dir)) {
    if (name.startsWith('.') || name === 'node_modules') continue;
    const full = join(dir, name);
    if (statSync(full).isDirectory()) walk(full, out); else out.push(full);
  }
  return out;
}
const read = (f) => readFileSync(f, 'utf8');
function lineAt(src) {
  const starts = [0];
  for (let i = 0; i < src.length; i++) if (src[i] === '\n') starts.push(i + 1);
  return (offset) => { let lo = 0, hi = starts.length - 1; while (lo < hi) { const m = (lo + hi + 1) >> 1; if (starts[m] <= offset) lo = m; else hi = m - 1; } return lo + 1; };
}

// ---------------------------------------------------------------- HTML
const VOID = new Set('area base br col embed hr img input link meta source track wbr'.split(' '));
const RAW = new Set(['script', 'style', 'textarea', 'title']);
const AUTO_CLOSE = { li: ['li'], option: ['option'], tr: ['tr'], td: ['td', 'th'], th: ['td', 'th'], dt: ['dt', 'dd'], dd: ['dt', 'dd'], p: ['p'] };
const ENTITIES = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: ' ', middot: '·', mdash: '—', ndash: '–', hellip: '…', copy: '©', rarr: '→', larr: '←', times: '×', euro: '€', pound: '£' };
const decode = (s) => s.replace(/&(#x[0-9a-f]+|#\d+|[a-z]+);/gi, (m, e) => e[0] === '#'
  ? String.fromCodePoint(e[1].toLowerCase() === 'x' ? parseInt(e.slice(2), 16) : Number(e.slice(1))) : ENTITIES[e.toLowerCase()] ?? m);

function parseHtml(src) {
  const line = lineAt(src);
  const root = { tag: '#root', attrs: new Map(), children: [], parent: null, line: 1 };
  const elements = [];
  let cur = root;
  let i = 0;
  const START = /<([a-zA-Z][\w:-]*)((?:\s+[^\s"'>/=]+(?:\s*=\s*(?:"[^"]*"|'[^']*'|[^\s"'=<>`]+))?)*)\s*(\/?)>/y;
  const END = /<\/([a-zA-Z][\w:-]*)\s*>/y;
  const ATTR = /([^\s"'>/=]+)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'=<>`]+)))?/g;
  const text = (s, at) => { if (s) cur.children.push({ tag: '#text', text: decode(s), line: line(at), parent: cur }); };
  while (i < src.length) {
    const lt = src.indexOf('<', i);
    if (lt < 0) { text(src.slice(i), i); break; }
    text(src.slice(i, lt), i);
    if (src.startsWith('<!--', lt)) { const e = src.indexOf('-->', lt + 4); i = e < 0 ? src.length : e + 3; continue; }
    if (src[lt + 1] === '!' || src[lt + 1] === '?') { const e = src.indexOf('>', lt); i = e < 0 ? src.length : e + 1; continue; }
    END.lastIndex = lt;
    let m = END.exec(src);
    if (m) {
      const tag = m[1].toLowerCase();
      for (let n = cur; n !== root; n = n.parent) if (n.tag === tag) { cur = n.parent; break; }
      i = END.lastIndex;
      continue;
    }
    START.lastIndex = lt;
    m = START.exec(src);
    if (!m) { text('<', lt); i = lt + 1; continue; }
    const tag = m[1].toLowerCase();
    const attrs = new Map();
    for (const a of m[2].matchAll(ATTR)) attrs.set(a[1].toLowerCase(), decode(a[2] ?? a[3] ?? a[4] ?? ''));
    if (AUTO_CLOSE[tag]?.includes(cur.tag)) cur = cur.parent;
    const el = { tag, attrs, children: [], parent: cur, line: line(lt) };
    cur.children.push(el);
    elements.push(el);
    i = START.lastIndex;
    if (RAW.has(tag)) {
      const close = src.toLowerCase().indexOf(`</${tag}`, i);
      const end = close < 0 ? src.length : close;
      el.raw = src.slice(i, end);
      el.rawLine = line(i);
      if (tag === 'title' || tag === 'textarea') el.children.push({ tag: '#text', text: decode(el.raw), line: el.line, parent: el });
      const gt = close < 0 ? src.length : src.indexOf('>', close);
      i = gt < 0 ? src.length : gt + 1;
    } else if (!VOID.has(tag) && !m[3]) {
      cur = el;
    }
  }
  return { root, elements, src };
}
const attr = (el, name) => el.attrs.get(name);
const has = (el, name) => el.attrs.has(name);
const hiddenFromAll = (el) => attr(el, 'aria-hidden') === 'true' || has(el, 'hidden');
function textOf(node) {
  if (node.tag === '#text') return node.text;
  if (node.tag === 'script' || node.tag === 'style' || hiddenFromAll(node)) return '';
  if (node.tag === 'img') return attr(node, 'alt') || '';
  if (node.tag === 'svg') { const t = node.children.find((c) => c.tag === 'title'); return attr(node, 'aria-label') || (t ? textOf(t) : ''); }
  return node.children.map(textOf).join(' ');
}
const clean = (s) => s.replace(/\s+/g, ' ').trim();
const ancestors = function* (el) { for (let n = el.parent; n && n.tag !== '#root'; n = n.parent) yield n; };
const short = (el) => {
  const keep = ['id', 'class', 'type', 'name', 'href', 'src', 'role'].filter((k) => has(el, k)).map((k) => ` ${k}="${attr(el, k).slice(0, 40)}"`);
  return `<${el.tag}${keep.join('')}>`;
};

// ---------------------------------------------------------------- CSS
const stripComments = (css) => css.replace(/\/\*[\s\S]*?\*\//g, (c) => c.replace(/[^\n]/g, ' '));
function declarations(css, firstLine = 1) {
  const src = stripComments(css);
  const line = lineAt(src);
  const out = [];
  for (const m of src.matchAll(/([-\w]+)\s*:\s*([^;{}]+?)\s*(?=;|})/g)) out.push({ prop: m[1].toLowerCase(), value: m[2].trim(), line: firstLine + line(m.index) - 1 });
  return out;
}
const inlineDeclarations = (style, line) => style.split(';').map((d) => d.split(':')).filter((p) => p.length >= 2 && p[0].trim())
  .map(([p, ...v]) => ({ prop: p.trim().toLowerCase(), value: v.join(':').trim(), line }));

const NAMED = new Set(('aliceblue antiquewhite aqua aquamarine azure beige bisque black blanchedalmond blue blueviolet brown burlywood cadetblue chartreuse chocolate coral cornflowerblue cornsilk crimson cyan darkblue darkcyan darkgoldenrod darkgray darkgreen darkgrey darkkhaki darkmagenta darkolivegreen darkorange darkorchid darkred darksalmon darkseagreen darkslateblue darkslategray darkslategrey darkturquoise darkviolet deeppink deepskyblue dimgray dimgrey dodgerblue firebrick floralwhite forestgreen fuchsia gainsboro ghostwhite gold goldenrod gray green greenyellow grey honeydew hotpink indianred indigo ivory khaki lavender lavenderblush lawngreen lemonchiffon lightblue lightcoral lightcyan lightgoldenrodyellow lightgray lightgreen lightgrey lightpink lightsalmon lightseagreen lightskyblue lightslategray lightslategrey lightsteelblue lightyellow lime limegreen linen magenta maroon mediumaquamarine mediumblue mediumorchid mediumpurple mediumseagreen mediumslateblue mediumspringgreen mediumturquoise mediumvioletred midnightblue mintcream mistyrose moccasin navajowhite navy oldlace olive olivedrab orange orangered orchid palegoldenrod palegreen paleturquoise palevioletred papayawhip peachpuff peru pink plum powderblue purple rebeccapurple red rosybrown royalblue saddlebrown salmon sandybrown seagreen seashell sienna silver skyblue slateblue slategray slategrey snow springgreen steelblue tan teal thistle tomato turquoise violet wheat white whitesmoke yellow yellowgreen').split(' '));
const COLOUR_PROPS = /^(color|background(-color|-image)?|border(-(top|right|bottom|left|block|inline)(-start|-end)?)?(-color)?|outline(-color)?|fill|stroke|(box|text)-shadow|text-decoration(-color)?|caret-color|accent-color|column-rule(-color)?|stop-color|flood-color|lighting-color|scrollbar-color)$/;
const RAW_COLOUR = /#(?:[0-9a-f]{8}|[0-9a-f]{6}|[0-9a-f]{3,4})\b|\b(?:rgba?|hsla?|hwb|lab|lch|oklab|oklch|color)\(/i;
const LENGTH = /(-?\d*\.?\d+)(px|rem|em|pt|pc|vh|vw|vmin|vmax|svh|dvh|lvh|ch|ex|cm|mm|in|q)\b/gi;
const SPACING = /^(margin|padding)(-(top|right|bottom|left|block|inline)(-start|-end)?)?$|^(gap|row-gap|column-gap|grid-gap)$/;
const RADIUS = /^border(-(top|bottom|start|end)-(left|right|start|end))?-radius$/;
const MOTION = /^(transition|animation)(-duration|-delay)?$/;
const unwrap = (v) => v.replace(/url\([^)]*\)/gi, 'url()').replace(/var\(\s*--[\w-]+/g, 'var(');

function rawColour(value) {
  const v = unwrap(value);
  const m = RAW_COLOUR.exec(v);
  return m ? (m[0].endsWith('(') ? v.slice(m.index, v.indexOf(')', m.index) + 1 || undefined) : m[0]) : null;
}
function namedColour(prop, value) {
  if (!COLOUR_PROPS.test(prop)) return null;
  for (const w of unwrap(value).toLowerCase().split(/[^a-z]+/)) if (NAMED.has(w)) return w;
  return null;
}

// Rules for one declaration; returns a message or null. Custom properties (--x) are only checked for raw colours.
function ruleFor({ prop, value }) {
  const colour = rawColour(value) || namedColour(prop, value);
  if (colour) return `${prop}: ${value} uses the raw colour ${colour}. Use a colour token such as var(--text), var(--muted), var(--accent) or var(--danger); colours live only in ui/tokens.css`;
  if (prop.startsWith('--')) return null;
  if (prop === 'font-size' && !/^(var\(--text-(sm|md|lg|xl|2xl)\)|inherit|1em|100%)$/.test(value)) {
    return `font-size: ${value} is not on the type scale. Use var(--text-sm), var(--text-md), var(--text-lg), var(--text-xl) or var(--text-2xl)`;
  }
  if (prop === 'font' && value !== 'inherit') return `font: ${value}: do not use the font shorthand. Set font-size: var(--text-...) and font-weight: var(--weight-...) separately`;
  if (prop === 'font-family' && !/var\(--(font|mono)\)|^inherit$/.test(value)) return `font-family: ${value}: use var(--font) or var(--mono); no other fonts (none can be fetched)`;
  if (SPACING.test(prop)) {
    for (const m of value.matchAll(LENGTH)) {
      if (Math.abs(Number(m[1])) === 0 || (m[2].toLowerCase() === 'px' && Math.abs(Number(m[1])) <= 2)) continue;
      return `${prop}: ${value}: ${m[0]} is not on the spacing scale. Use var(--space-1) 4px, -2 8px, -3 12px, -4 16px, -5 20px, -6 24px, -8 32px, -10 40px, -12 48px, -16 64px, -20 80px (0, 1px and 2px are allowed)`;
    }
  }
  if (RADIUS.test(prop)) {
    for (const m of value.matchAll(LENGTH)) if (Number(m[1]) !== 0) return `${prop}: ${value}: use var(--radius-sm), var(--radius), var(--radius-lg) or var(--radius-full)`;
  }
  if (MOTION.test(prop)) {
    const t = /(^|[\s,(])(\d*\.?\d+)(ms|s)\b/i.exec(value);
    if (t && Number(t[2]) !== 0) return `${prop}: ${value}: ${t[2]}${t[3]} is a raw duration. Use var(--dur-fast), var(--dur) or var(--dur-slow) so reduced motion is honoured`;
  }
  return null;
}

// ---------------------------------------------------------------- colours and contrast
function parseColour(s) {
  s = s.trim().toLowerCase();
  let m = /^#([0-9a-f]{3,8})$/.exec(s);
  if (m) {
    let h = m[1];
    if (h.length === 3 || h.length === 4) h = [...h].map((c) => c + c).join('');
    if (h.length !== 6 && h.length !== 8) return null;
    return [0, 2, 4].map((k) => parseInt(h.slice(k, k + 2), 16)).concat(h.length === 8 ? parseInt(h.slice(6), 16) / 255 : 1);
  }
  m = /^(rgba?|hsla?)\(([^)]*)\)$/.exec(s);
  if (!m) return null;
  const parts = m[2].replace(/\//g, ' ').split(/[\s,]+/).filter(Boolean);
  if (parts.length < 3) return null;
  const num = (p, scale) => (p.endsWith('%') ? (parseFloat(p) / 100) * scale : parseFloat(p));
  const a = parts[3] === undefined ? 1 : num(parts[3], 1);
  if (m[1].startsWith('rgb')) return [num(parts[0], 255), num(parts[1], 255), num(parts[2], 255), a];
  const h = (parseFloat(parts[0]) % 360 + 360) % 360, sat = parseFloat(parts[1]) / 100, l = parseFloat(parts[2]) / 100;
  const f = (n) => { const k = (n + h / 30) % 12; return 255 * (l - sat * Math.min(l, 1 - l) * Math.max(-1, Math.min(k - 3, 9 - k, 1))); };
  return [f(0), f(8), f(4), a];
}
const over = (fg, bg) => [0, 1, 2].map((k) => fg[k] * fg[3] + bg[k] * (1 - fg[3])).concat(1);
const luminance = (c) => { const [r, g, b] = c.slice(0, 3).map((v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; }); return 0.2126 * r + 0.7152 * g + 0.0722 * b; };
const contrast = (a, b) => { const x = luminance(a), y = luminance(b); return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05); };
function splitTop(s) { const out = []; let depth = 0, start = 0; for (let i = 0; i < s.length; i++) { if (s[i] === '(') depth++; else if (s[i] === ')') depth--; else if (s[i] === ',' && depth === 0) { out.push(s.slice(start, i)); start = i + 1; } } out.push(s.slice(start)); return out.map((x) => x.trim()); }
function stripLightDark(v) {
  let out = '', i = 0;
  for (;;) {
    const at = v.indexOf('light-dark(', i);
    if (at < 0) return out + v.slice(i);
    out += v.slice(i, at);
    let depth = 0, j = at + 'light-dark'.length;
    for (; j < v.length; j++) { if (v[j] === '(') depth++; else if (v[j] === ')' && --depth === 0) break; }
    i = j + 1;
  }
}

// Text 4.5:1; large text and parts of controls 3:1. Every pair is checked in both themes.
const TEXT = ['text', 'muted', 'link', 'success', 'warning', 'danger', 'info'];
const PAIRS = [
  ...TEXT.flatMap((fg) => ['bg', 'surface', 'surface-2'].map((bg) => [fg, bg, 4.5, 'text'])),
  ['text', 'field', 4.5, 'text'], ['muted', 'field', 4.5, 'placeholder'],
  ['accent-text', 'accent', 4.5, 'primary button'], ['accent-text', 'accent-hover', 4.5, 'primary button, hover'],
  ['link', 'accent-soft', 4.5, 'accent badge'], ['text', 'accent-soft', 4.5, 'selected item'],
  ...['success', 'warning', 'danger', 'info'].flatMap((k) => [[k, `${k}-soft`, 4.5, `${k} badge`], ['text', `${k}-soft`, 4.5, `${k} alert`]]),
  ['bg', 'text', 4.5, 'tooltip'],
  ...['bg', 'surface', 'field'].map((bg) => ['border-strong', bg, 3, 'control edge']),
  ['accent', 'bg', 3, 'focus ring'], ['accent', 'surface', 3, 'checked control'],
];

function readTokens(file) {
  const src = stripComments(read(file));
  const tokens = new Map();
  // Only the first definition counts: later ones are the reduced-motion overrides.
  for (const d of declarations(src)) if (d.prop.startsWith('--') && !tokens.has(d.prop)) tokens.set(d.prop, d);
  return { src, tokens };
}
function themeColour(tokens, name, theme, seen = new Set()) {
  const d = tokens.get(`--${name}`);
  if (!d) return { error: `--${name} is not defined` };
  if (seen.has(name)) return { error: `--${name} refers to itself` };
  seen.add(name);
  let v = d.value.trim();
  const ld = /^light-dark\((.*)\)$/s.exec(v);
  if (ld) { const both = splitTop(ld[1]); if (both.length !== 2) return { error: `--${name}: light-dark() needs two colours, light first` }; v = both[theme === 'light' ? 0 : 1]; }
  const ref = /^var\(--([\w-]+)\)$/.exec(v);
  if (ref) return themeColour(tokens, ref[1], theme, seen);
  const c = parseColour(v);
  return c ? { colour: c, line: d.line } : { error: `--${name}: cannot read "${v}" as a colour; write it as #rrggbb, rgb() or hsl() so its contrast can be computed` };
}

// ---------------------------------------------------------------- the folder
if (!existsSync(FOLDER) || !statSync(FOLDER).isDirectory()) {
  test('pages folder', () => assert.fail(`There is no folder ${show(FOLDER)}. Build your pages in site\\ (index.html first), or name the folder: node test/page.test.mjs <folder>`));
} else {
  const files = walk(FOLDER);
  const pages = files.filter((f) => extname(f).toLowerCase() === '.html');
  const cssFiles = files.filter((f) => extname(f).toLowerCase() === '.css');
  const jsFiles = files.filter((f) => /\.(m?js)$/i.test(f));
  const isTokens = (f) => basename(f).toLowerCase() === 'tokens.css';
  const tokenFile = cssFiles.find(isTokens);
  const kitJs = jsFiles.find((f) => basename(f) === 'ui.js');
  const kitIcons = new Set(kitJs ? [...read(kitJs).matchAll(/^\s+'?([a-z][a-z-]*)'?: [`']</gm)].map((m) => m[1]) : []);
  const parsed = new Map(pages.map((p) => [p, parseHtml(read(p))]));

  // Everything defined anywhere: custom properties and class names.
  const defined = new Set();
  const classes = new Set();
  const scriptText = [];
  for (const f of cssFiles) {
    const css = stripComments(read(f));
    for (const d of declarations(css)) if (d.prop.startsWith('--')) defined.add(d.prop);
    for (const m of css.replace(/\{[^{}]*\}/g, '{}').matchAll(/\.(-?[a-zA-Z_][\w-]*)/g)) classes.add(m[1]);
  }
  for (const f of jsFiles) scriptText.push(read(f));
  for (const { elements } of parsed.values()) {
    for (const el of elements) {
      if (el.tag === 'style') {
        const css = stripComments(el.raw);
        for (const d of declarations(css)) if (d.prop.startsWith('--')) defined.add(d.prop);
        for (const m of css.replace(/\{[^{}]*\}/g, '{}').matchAll(/\.(-?[a-zA-Z_][\w-]*)/g)) classes.add(m[1]);
      }
      if (el.tag === 'script') scriptText.push(el.raw);
      for (const d of inlineDeclarations(attr(el, 'style') || '', el.line)) if (d.prop.startsWith('--')) defined.add(d.prop);
    }
  }
  const scripts = scriptText.join('\n');
  for (const m of scripts.matchAll(/['"`](--[\w-]+)['"`]/g)) defined.add(m[1]);

  const undefinedVars = (value) => [...value.matchAll(/var\(\s*(--[\w-]+)\s*\)/g)].map((m) => m[1]).filter((v) => !defined.has(v));
  function cssProblems(decls, where) {
    const out = [];
    for (const d of decls) {
      const r = ruleFor(d);
      if (r) out.push(`${where}:${d.line}: ${r}`);
      for (const v of undefinedVars(d.value)) out.push(`${where}:${d.line}: ${d.prop}: var(${v}) is not defined anywhere. The tokens are listed in DESIGN.md (for example --space-4, --text-md, --surface)`);
    }
    return out;
  }
  const NETWORK = /^(https?:)?\/\//i;
  // Throws the problems as plain text: the stack of the checker itself would only hide them.
  // The recipes' own sentences (text and the strings in their scripts), to find the ones a page still carries.
  const RECIPES = join(dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..', 'recipes');
  const GENERIC = new Set(['Skip to content', 'Discard changes', 'Save settings', 'Switch theme']);
  const recipeWords = new Set();
  if (existsSync(RECIPES)) for (const f of readdirSync(RECIPES).filter((x) => x.endsWith('.html'))) {
    const r = read(join(RECIPES, f));
    const body = r.replace(/<(script|style)\b[\s\S]*?<\/\1>/gi, ' ').replace(/<!--[\s\S]*?-->/g, ' ');
    const found = [...body.split(/<[^>]+>/).map((t) => decode(t))];
    for (const m of r.matchAll(/<script>([\s\S]*?)<\/script>/g)) for (const q of m[1].matchAll(/['`]([^'`\n]{12,})['`]/g)) if (!/[<>{}=\\]/.test(q[1])) found.push(q[1]);
    // The recipe's sample data: a seed still holding it has not been replaced.
    for (const m of r.matchAll(/<script type="application\/json" id="seed">([\s\S]*?)<\/script>/g)) for (const q of m[1].matchAll(/"([^"\n]{12,})"/g)) found.push(q[1]);
    for (const t of found.map(clean)) if (t.length >= 12 && t.includes(' ') && !GENERIC.has(t)) recipeWords.add(t);
  }
  const fail = (problems, intro) => { if (!problems.length) return; const e = new Error(`${intro}\n  ${problems.join("\n  ")}`); e.stack = e.message; throw e; };

  test(`pages found in ${show(FOLDER)}`, () => {
    if (!pages.length) assert.fail(`No .html page in ${show(FOLDER)}. Build the page as ${show(FOLDER)}/index.html (copy the nearest recipe there first).`);
  });

  for (const [page, doc] of parsed) {
    const at = `${show(page)}`;
    const { elements, src } = doc;
    const byTag = (t) => elements.filter((e) => e.tag === t);
    const ids = new Map();
    for (const el of elements) if (has(el, 'id')) ids.set(attr(el, 'id'), (ids.get(attr(el, 'id')) || 0) + 1);
    const nameOf = (el) => {
      const by = attr(el, 'aria-labelledby');
      if (by) return clean(by.split(/\s+/).map((id) => { const t = elements.find((e) => attr(e, 'id') === id); return t ? textOf(t) : ''; }).join(' '));
      return clean(attr(el, 'aria-label') || '') || clean(textOf(el)) || clean(attr(el, 'title') || '');
    };

    test(`${at}: page basics (doctype, lang, charset, viewport, title, kit files)`, () => {
      const p = [];
      if (!/^\s*(<!--[\s\S]*?-->\s*)*<!doctype html>/i.test(src)) p.push(`${at}:1: start the file with <!doctype html>`);
      const html = byTag('html')[0];
      if (!html || !clean(attr(html, 'lang') || '')) p.push(`${at}:${html?.line ?? 1}: give <html> a language, such as <html lang="en">`);
      if (html && has(html, 'data-theme')) p.push(`${at}:${html.line}: remove data-theme from <html>: the page must follow the system theme (and the theme button); look.html sets each theme to test it`);
      if (!byTag('meta').some((m) => has(m, 'charset'))) p.push(`${at}: add <meta charset="utf-8"> at the top of <head>`);
      const vp = byTag('meta').find((m) => attr(m, 'name') === 'viewport');
      if (!vp || !/width=device-width/.test(attr(vp, 'content') || '')) p.push(`${at}: add <meta name="viewport" content="width=device-width, initial-scale=1"> to <head>`);
      else if (/user-scalable\s*=\s*(no|0)|maximum-scale\s*=\s*1(\.0)?\b/.test(attr(vp, 'content'))) p.push(`${at}:${vp.line}: the viewport must let people zoom: remove user-scalable=no and maximum-scale=1`);
      const title = byTag('title')[0];
      const tt = title ? clean(textOf(title)) : '';
      if (!tt || /^(document|untitled|page|title)$/i.test(tt)) p.push(`${at}:${title?.line ?? 1}: give the page a real <title> that names it, such as "Orders · Northside Bakery"`);
      const sheets = byTag('link').filter((l) => /stylesheet/i.test(attr(l, 'rel') || '')).map((l) => attr(l, 'href') || '');
      const ti = sheets.findIndex((h) => /(^|\/)tokens\.css$/i.test(h));
      const bi = sheets.findIndex((h) => /(^|\/)base\.css$/i.test(h));
      if (ti < 0) p.push(`${at}: link the tokens in <head>: <link rel="stylesheet" href="ui/tokens.css"> (then ui/base.css)`);
      if (bi >= 0 && ti > bi) p.push(`${at}: link ui/tokens.css before ui/base.css`);
      const usesUi = elements.some((e) => ['data-open', 'data-close', 'data-theme-toggle', 'data-nav-toggle'].some((a) => has(e, a)) || attr(e, 'role') === 'tablist'
        || (e.tag === 'use' && (attr(e, 'href') || attr(e, 'xlink:href') || '').startsWith('#i-'))) || /\bUI\.\w+\(/.test(byTag('script').map((s) => s.raw).join('\n'));
      if (usesUi && !byTag('script').some((s) => /(^|\/)ui\.js$/.test(attr(s, 'src') || ''))) p.push(`${at}: this page uses the kit's icons or helpers; load them in <head>: <script src="ui/ui.js"></script>`);
      const ui = byTag('script').find((s) => /(^|\/)ui\.js$/.test(attr(s, 'src') || ''));
      if (ui && (has(ui, 'defer') || has(ui, 'async'))) p.push(`${at}:${ui.line}: load ui/ui.js without ${has(ui, 'defer') ? 'defer' : 'async'}: <script src="ui/ui.js"></script>. Then UI is ready for the page's own script, and look.html sees the errors it throws`);
      fail(p, 'Fix the page basics:');
    });

    test(`${at}: its data is kept with UI.load, with sample data for ?seed=1`, () => {
      const p = [];
      const own = byTag('script').filter((s) => !has(s, 'src') && !/json/i.test(attr(s, 'type') || ''));
      const linked = byTag('script').map((s) => attr(s, 'src') || '').filter((src) => src && !NETWORK.test(src) && !/(^|\/)ui\.js$/.test(src))
        .map((src) => resolve(dirname(page), src.split(/[?#]/)[0])).filter((f) => existsSync(f));
      const code = [...own.map((s) => s.raw), ...linked.map(read)].join('\n');
      const store = /\b(localStorage|sessionStorage|indexedDB)\b/.exec(code);
      if (store) p.push(`${at}: keep the page's data with UI.load('key', empty) and UI.save('key', value) instead of ${store[1]}, so that look.html can start the page empty (?seed=0) and filled (?seed=1)`);
      const keys = [...new Set([...code.matchAll(/UI\.load\(\s*(['"`])([^'"`]+)\1/g)].map((m) => m[2]))];
      // An empty state the script draws or shows: the class empty in its markup or strings, or a hidden .empty on the page.
      const emptyShown = /class=["'][^"']*\bempty\b|["'`]\.?empty["'`]|\.empty\b/.test(code) ||elements.some((e) => (attr(e, 'class') || '').split(/\s+/).includes('empty') && has(e, 'hidden'));
      const seed = elements.find((e) => e.tag === 'script' && attr(e, 'id') === 'seed');
      const example = (ks) => `<script type="application/json" id="seed">{${ks.map((k) => `"${k}": [three or more entries as a person using the page would have]`).join(', ')}}</script>`;
      if (!keys.length && (emptyShown || store)) {
        p.push(`${at}: this page keeps data or shows an empty state from its script. Load the data with const items = UI.load('items', []), save it with UI.save('items', items), and put sample data before the page's script: ${example(['items'])}`);
      } else if (keys.length && !seed) {
        p.push(`${at}: the page loads ${keys.map((k) => `"${k}"`).join(', ')} with UI.load but has no sample data for ?seed=1. Put it before the page's script: ${example(keys)}`);
      } else if (keys.length) {
        let data;
        if (!/^application\/json$/i.test(attr(seed, 'type') || '')) p.push(`${at}:${seed.line}: give the seed type="application/json": <script type="application/json" id="seed">`);
        try { data = JSON.parse(seed.raw); } catch (e) { p.push(`${at}:${seed.rawLine}: the seed is not valid JSON (${e.message}). Write it as JSON: double quotes, no comments, no trailing commas`); }
        if (data !== undefined && (data === null || typeof data !== 'object' || Array.isArray(data))) { p.push(`${at}:${seed.rawLine}: the seed must be one object with a field per UI.load key: {${keys.map((k) => `"${k}": ...`).join(', ')}}`); data = undefined; }
        if (data) for (const k of keys) {
          const v = data[k];
          if (v === undefined) p.push(`${at}:${seed.rawLine}: the page calls UI.load('${k}'), but the seed has no "${k}"`);
          else if (Array.isArray(v) && v.length < 3) p.push(`${at}:${seed.rawLine}: the seed's "${k}" has ${v.length} entr${v.length === 1 ? 'y' : 'ies'}; give at least 3, as a person using the page would have, so that ?seed=1 shows the page filled`);
          else if (!Array.isArray(v) && (v === null || v === '' || v === 0 || v === false || (typeof v === 'object' && !Object.keys(v).length))) p.push(`${at}:${seed.rawLine}: the seed's "${k}" is empty, so ?seed=1 shows the page as empty as ?seed=0; fill it as a person using the page would have`);
        }
        const user = own.find((s) => /UI\.load\(/.test(s.raw));
        if (user && elements.indexOf(seed) > elements.indexOf(user)) p.push(`${at}:${seed.line}: put the seed before the script that calls UI.load (line ${user.line}); it is read when that script runs`);
      }
      fail(p, "Keep the page's data so it can be looked at empty and filled:");
    });

    test(`${at}: the recipe's words are replaced`, () => {
      const text = clean(decode(src.replace(/<!--[\s\S]*?-->/g, ' ').replace(/<[^>]+>/g, ' ')));
      const left = [...recipeWords].filter((w) => text.includes(w) || src.includes(w));
      fail(left.slice(0, 8).map((w) => `"${w}"`), `${at} still has ${left.length} sentence${left.length === 1 ? '' : 's'} of a recipe. Replace each with the plan's words (or remove that part):`);
    });

    test(`${at}: names, labels and focus`, () => {
      const p = [];
      for (const [id, n] of ids) if (n > 1) p.push(`${at}: the id "${id}" is used ${n} times; every id must be unique`);
      for (const el of elements) {
        const where = `${at}:${el.line} ${short(el)}`;
        if (el.tag === 'img' && !has(el, 'alt')) p.push(`${where}: no alt. Add alt="what the picture shows", or alt="" if it is only decoration`);
        const sprite = el.tag === 'svg' && el.children.some((c) => c.tag === 'symbol');
        if (el.tag === 'svg' && !hiddenFromAll(el) && !sprite && ![...ancestors(el)].some((a) => a.tag === 'svg' || hiddenFromAll(a))) {
          const named = attr(el, 'role') === 'img' && (clean(attr(el, 'aria-label') || '') || has(el, 'aria-labelledby') || el.children.some((c) => c.tag === 'title'));
          if (!named) p.push(`${where}: an inline <svg> needs aria-hidden="true" (an icon next to words) or role="img" with aria-label="what it shows" (a chart, a logo)`);
        }
        if (el.tag === 'use') {
          const href = attr(el, 'href') ?? attr(el, 'xlink:href') ?? '';
          if (href.startsWith('#')) {
            const id = href.slice(1);
            const known = ids.has(id) || (id.startsWith('i-') && kitIcons.has(id.slice(2)));
            if (!known) p.push(`${where} href="${href}": there is no such icon. The kit's icons: ${[...kitIcons].map((n) => `#i-${n}`).join(' ')}`);
          }
        }
        const type = (attr(el, 'type') || '').toLowerCase();
        const field = (el.tag === 'input' && !['hidden', 'submit', 'button', 'reset', 'image'].includes(type)) || el.tag === 'select' || el.tag === 'textarea';
        if (field) {
          const id = attr(el, 'id');
          const forLabel = id && elements.some((l) => l.tag === 'label' && attr(l, 'for') === id && clean(textOf(l)));
          const wrapped = [...ancestors(el)].some((a) => a.tag === 'label' && clean(textOf(a)));
          if (!forLabel && !wrapped && !clean(attr(el, 'aria-label') || '') && !has(el, 'aria-labelledby')) {
            p.push(`${where}: this field has no label. Add <label for="${id || 'its-id'}">What to enter</label>${id ? '' : ' and give the field that id'} (or aria-label for a search box)`);
          }
        }
        if (el.tag === 'button' || attr(el, 'role') === 'button' || (el.tag === 'input' && ['submit', 'button', 'reset'].includes(type))) {
          const name = el.tag === 'input' ? clean(attr(el, 'value') || attr(el, 'aria-label') || (type === 'submit' ? 'Submit' : '')) : nameOf(el);
          if (!name && !has(el, 'data-theme-toggle')) p.push(`${where}: this button has no name. Give it words, or aria-label="what it does" if it shows only an icon`);
          if (el.tag === 'button' && !has(el, 'type') && [...ancestors(el)].some((a) => a.tag === 'form')) p.push(`${where}: a button in a form needs type="submit" or type="button" (without it, it submits the form)`);
        }
        if (el.tag === 'a') {
          const href = attr(el, 'href');
          if (href === undefined) p.push(`${where}: a link needs href. For an action, use <button type="button"> instead`);
          else if (href === '#' || /^javascript:/i.test(href)) p.push(`${where}: href="${href}" goes nowhere. Link to a real page or #id, or use <button type="button"> for an action`);
          if (!nameOf(el)) p.push(`${where}: this link has no words. Give it text, or aria-label="where it goes" if it shows only an icon`);
        }
        if (el.tag === 'dialog' && !has(el, 'aria-labelledby') && !clean(attr(el, 'aria-label') || '')) p.push(`${where}: give the dialog a name: aria-labelledby="the id of its h2"`);
        if (el.tag === 'table' && !elements.some((th) => th.tag === 'th' && [...ancestors(th)].includes(el))) p.push(`${where}: a table needs a header row of <th> cells`);
        const ti = Number(attr(el, 'tabindex'));
        if (ti > 0) p.push(`${where}: tabindex="${attr(el, 'tabindex')}": never use a positive tabindex; order the HTML instead (tabindex="0" or "-1" only)`);
        if (has(el, 'onclick') && !['a', 'button', 'input', 'select', 'textarea', 'summary', 'label', 'form'].includes(el.tag)) p.push(`${where}: a clickable <${el.tag}> cannot be reached with the keyboard; use <button type="button">`);
        for (const a of ['for', 'aria-labelledby', 'aria-describedby', 'aria-controls', 'list']) {
          if (!has(el, a) || (el.tag === 'output' && a === 'for')) continue;
          for (const id of attr(el, a).split(/\s+/).filter(Boolean)) if (!ids.has(id)) p.push(`${where}: ${a}="${attr(el, a)}" points to the id "${id}", which is not on the page`);
        }
      }
      fail(p, 'Every image, field, button and link needs a name people (and screen readers) can use:');
    });

    test(`${at}: headings in order`, () => {
      const p = [];
      const hs = elements.filter((e) => /^h[1-6]$/.test(e.tag));
      const h1 = hs.filter((h) => h.tag === 'h1');
      if (h1.length !== 1) p.push(`${at}: the page has ${h1.length} <h1>; it needs exactly one, naming the page`);
      let prev = 0;
      for (const h of hs) {
        const lv = Number(h.tag[1]);
        if (!clean(textOf(h))) p.push(`${at}:${h.line}: <${h.tag}> is empty`);
        if (prev && lv > prev + 1) p.push(`${at}:${h.line}: <${h.tag}> "${clean(textOf(h)).slice(0, 40)}" follows an <h${prev}>; do not skip a level (use <h${prev + 1}>, and style its size with a class)`);
        prev = lv;
      }
      fail(p, 'Headings must form an outline:');
    });

    test(`${at}: nothing from the network, every local file exists`, () => {
      const p = [];
      const dir = dirname(page);
      const local = (ref) => { const path = ref.split(/[?#]/)[0]; try { return decodeURIComponent(path); } catch { return path; } };
      for (const el of elements) {
        const refs = [];
        for (const a of ['src', 'href', 'poster', 'data', 'xlink:href', 'action']) if (has(el, a)) refs.push([a, attr(el, a)]);
        for (const a of ['srcset', 'imagesrcset']) if (has(el, a)) for (const part of attr(el, a).split(',')) refs.push([a, part.trim().split(/\s+/)[0]]);
        for (const [a, ref] of refs) {
          if (!ref) continue;
          const nav = el.tag === 'a' || el.tag === 'area';
          if (NETWORK.test(ref)) { if (!nav) p.push(`${at}:${el.line} ${short(el)}: ${a}="${ref}" loads from the network. There is no network: keep every file in ${show(FOLDER)} and use the system fonts (var(--font))`); continue; }
          if (/^(data:|mailto:|tel:|javascript:|#|blob:)/i.test(ref) || (el.tag === 'form' && a === 'action')) continue;
          const path = local(ref);
          if (path && !existsSync(resolve(dir, path))) p.push(`${at}:${el.line} ${short(el)}: ${a}="${ref}": the file ${show(resolve(dir, path))} does not exist`);
        }
        if (el.tag === 'a' && /^#./.test(attr(el, 'href') || '') && !ids.has(attr(el, 'href').slice(1))) p.push(`${at}:${el.line}: href="${attr(el, 'href')}" points to an id that is not on the page`);
        if (el.tag === 'link' && /preconnect|dns-prefetch/i.test(attr(el, 'rel') || '')) p.push(`${at}:${el.line}: remove <link rel="${attr(el, 'rel')}">; nothing is fetched from the network`);
      }
      for (const s of byTag('style')) for (const m of s.raw.matchAll(/(?:url\(\s*['"]?|@import\s+['"])((?:https?:)?\/\/[^'")\s]+)/gi)) p.push(`${at}:${s.rawLine}: <style> loads ${m[1]} from the network; use local files and var(--font)`);
      for (const s of byTag('script')) p.push(...networkInJs(s.raw, `${at}:${s.rawLine} <script>`));
      fail(p, 'The page must work without a network:');
    });

    test(`${at}: colours, sizes, spacing and motion only from the tokens`, () => {
      const p = [];
      for (const s of byTag('style')) p.push(...cssProblems(declarations(s.raw, s.rawLine), at));
      let inline = 0;
      for (const el of elements) {
        const decls = inlineDeclarations(attr(el, 'style') || '', el.line);
        if (decls.some((d) => !d.prop.startsWith('--'))) inline++;
        p.push(...cssProblems(decls, `${at}`).map((x) => `${x} (in a style attribute)`));
        for (const a of ['fill', 'stroke', 'stop-color', 'color', 'bgcolor', 'flood-color']) {
          const v = attr(el, a);
          if (v && el.tag !== 'meta' && !/^(none|currentcolor|inherit|transparent|url\(#[\w-]+\))$/i.test(v.trim())) p.push(`${at}:${el.line} ${short(el)}: ${a}="${v}" is a raw colour. Use fill="currentColor" (and a colour class), or a class from the kit such as .bar`);
        }
      }
      if (inline > MAX_INLINE_STYLES) p.push(`${at}: ${inline} elements have a style attribute; keep it to ${MAX_INLINE_STYLES} or fewer. Use the kit's classes, or one <style> block with your own classes (style="--x: 40%" for data values does not count)`);
      fail(p, 'Use the design tokens (DESIGN.md lists them):');
    });

    test(`${at}: classes exist`, () => {
      const p = [];
      const seen = new Set();
      for (const el of elements) {
        for (const c of (attr(el, 'class') || '').split(/\s+/).filter(Boolean)) {
          if (classes.has(c) || seen.has(c) || scripts.includes(c)) continue;
          seen.add(c);
          const near = closest(c, classes);
          p.push(`${at}:${el.line}: class "${c}" is not defined in any stylesheet${near ? ` (did you mean "${near}"?)` : ''}. Use a class from DESIGN.md, or define it in your <style> block`);
        }
      }
      fail(p, 'Every class must be defined:');
    });

    test(`${at}: real content`, () => {
      const p = [];
      const FILLER = /\blorem\b|\bipsum\b|dolor sit amet|\bTODO\b|\bFIXME\b|\bTBD\b|placeholder text|your (text|content|title|heading|company|logo) here|\bsample text\b|\basdf\b|\bfoo\b|\bbar baz\b/i;
      for (const el of elements) {
        for (const c of el.children) {
          if (c.tag !== '#text' || ['script', 'style'].includes(el.tag)) continue;
          const m = FILLER.exec(c.text);
          if (m) p.push(`${at}:${c.line}: "${m[0]}" is filler; write the real words for this page`);
        }
        for (const a of ['alt', 'aria-label', 'title', 'placeholder']) { const m = FILLER.exec(attr(el, a) || ''); if (m) p.push(`${at}:${el.line}: ${a} "${m[0]}" is filler; write the real words`); }
      }
      fail(p, 'Write real content:');
    });
  }

  function networkInJs(code, where) {
    const out = [];
    for (const m of code.matchAll(/(?:fetch|import|from|XMLHttpRequest|WebSocket|EventSource|sendBeacon|\.src\s*=|\.open)\s*\(?\s*['"`]((?:https?:|wss?:)?\/\/[^'"`\s]+)/g)) {
      out.push(`${where}: ${m[1]} is fetched from the network; there is none. Put the data in the page or a local file`);
    }
    return out;
  }

  for (const f of cssFiles.filter((x) => !isTokens(x))) {
    test(`${show(f)}: colours, sizes, spacing and motion only from the tokens`, () => {
      const css = read(f);
      const p = cssProblems(declarations(css), show(f));
      for (const m of stripComments(css).matchAll(/(?:url\(\s*['"]?|@import\s+['"]?)((?:https?:)?\/\/[^'")\s]+)/gi)) p.push(`${show(f)}: loads ${m[1]} from the network; use local files and var(--font)`);
      fail(p, 'Use the design tokens (DESIGN.md lists them):');
    });
  }
  for (const f of jsFiles) {
    test(`${show(f)}: nothing from the network`, () => fail(networkInJs(read(f), show(f)), 'The page must work without a network:'));
  }

  test('tokens: both themes define every colour', () => {
    if (!tokenFile) assert.fail(`There is no tokens.css in ${show(FOLDER)}. Copy the kit: it must be at ${show(FOLDER)}/ui/tokens.css`);
    const { src, tokens } = readTokens(tokenFile);
    const p = [];
    for (const [name, d] of tokens) {
      const rest = stripLightDark(d.value);
      if (RAW_COLOUR.test(unwrap(rest)) || NAMED.has(rest.trim().toLowerCase())) p.push(`${show(tokenFile)}:${d.line}: ${name} has one colour for both themes; write light-dark(LIGHT, DARK)`);
      for (const m of d.value.matchAll(/light-dark\(/g)) {
        let depth = 0, j = m.index + 10;
        for (; j < d.value.length; j++) { if (d.value[j] === '(') depth++; else if (d.value[j] === ')' && --depth === 0) break; }
        if (splitTop(d.value.slice(m.index + 11, j)).length !== 2) p.push(`${show(tokenFile)}:${d.line}: ${name}: light-dark() takes exactly two colours, light first, then dark`);
      }
    }
    if (!/:root\s*\{[^}]*color-scheme:\s*(dark\s+light|light\s+dark)/.test(src)) p.push(`${show(tokenFile)}: :root must keep color-scheme: dark light (so the page follows the system theme)`);
    for (const t of ['dark', 'light']) if (!new RegExp(`\\[data-theme="?${t}"?\\]\\s*\\{[^}]*color-scheme:\\s*${t}`).test(src)) p.push(`${show(tokenFile)}: keep [data-theme="${t}"] { color-scheme: ${t}; } (the theme button and look.html use it)`);
    fail(p, 'Both themes must be complete:');
  });

  test('tokens: text and controls have enough contrast in both themes', () => {
    if (!tokenFile) assert.fail('There is no tokens.css (see the test above).');
    const { tokens } = readTokens(tokenFile);
    const p = [];
    for (const theme of ['dark', 'light']) {
      const bgBase = themeColour(tokens, 'bg', theme).colour || [0, 0, 0, 1];
      for (const [fgName, bgName, need, use] of PAIRS) {
        const fg = themeColour(tokens, fgName, theme), bg = themeColour(tokens, bgName, theme);
        if (fg.error || bg.error) { p.push(`${theme}: ${fg.error || bg.error}`); continue; }
        const back = over(bg.colour, bgBase);
        const ratio = contrast(over(fg.colour, back), back);
        if (ratio + 1e-9 < need) p.push(`${theme} theme: --${fgName} on --${bgName} (${use}) has contrast ${ratio.toFixed(2)}:1; it needs ${need}:1. Make --${fgName} ${theme === 'dark' ? 'lighter' : 'darker'} in its ${theme} half (${show(tokenFile)}:${fg.line})`);
      }
    }
    fail([...new Set(p)], 'Contrast is too low (WCAG: 4.5:1 for text, 3:1 for large text and control edges):');
  });

  test('summary', () => {
    for (const [page, { elements }] of parsed) {
      const hs = elements.filter((e) => /^h[1-6]$/.test(e.tag)).map((h) => `${'  '.repeat(Number(h.tag[1]) - 1)}${h.tag} ${clean(textOf(h)).slice(0, 60)}`);
      const count = (f) => elements.filter(f).length;
      const icons = [...new Set(elements.filter((e) => e.tag === 'use').map((e) => (attr(e, 'href') || '').replace('#i-', '')))];
      console.log(`${show(page)}: ${count((e) => e.tag === 'button')} buttons, ${count((e) => ['input', 'select', 'textarea'].includes(e.tag))} fields, ${count((e) => e.tag === 'a')} links, icons: ${icons.join(' ') || 'none'}\n${hs.map((h) => `    ${h}`).join('\n')}`);
    }
  });
}

function closest(word, set) {
  let best = null, bestD = 4;
  for (const c of set) {
    const d = distance(word, c);
    if (d < bestD) { best = c; bestD = d; }
  }
  return best;
}
function distance(a, b) {
  const row = Array.from({ length: b.length + 1 }, (_, i) => i);
  for (let i = 1; i <= a.length; i++) {
    let prev = row[0]; row[0] = i;
    for (let j = 1; j <= b.length; j++) { const t = row[j]; row[j] = Math.min(row[j] + 1, row[j - 1] + 1, prev + (a[i - 1] === b[j - 1] ? 0 : 1)); prev = t; }
  }
  return row[b.length];
}
