// Theme: palettes, type scale, spacing, the frame and its safe area. Named values only.

export const W = 1280;
export const H = 720;
export const FRAME = { x: 0, y: 0, w: W, h: H };
// Keep text and important shapes inside SAFE (64 px from every edge; the tests require 48).
export const SAFE = { x: 64, y: 64, w: W - 128, h: H - 128 };

// Spacing grid: multiples of 8.
export const SPACE = { xs: 8, s: 16, m: 24, l: 40, xl: 64 };

// Each palette names roles, not colours. Use only these roles in a film.
export const PALETTES = {
  dark: {
    bg: '#0e1116', surface: '#1b2029', line: '#3a4250', text: '#e8ebf0', muted: '#8b94a3',
    accent: '#f5a524', accent2: '#4aa8ff', good: '#3ccf8e', bad: '#f0555a',
  },
  light: {
    bg: '#f6f4ef', surface: '#ffffff', line: '#cfcac0', text: '#1d1f24', muted: '#6b6f78',
    accent: '#d9480f', accent2: '#1c6dd0', good: '#2b8a3e', bad: '#c92a2a',
  },
  contrast: {
    bg: '#000000', surface: '#111111', line: '#9a9a9a', text: '#ffffff', muted: '#c8c8c8',
    accent: '#ffd400', accent2: '#00e5ff', good: '#00e676', bad: '#ff5252',
  },
};

// The film's palette: call usePalette('light') once at the top of film.mjs (module level, not inside renderFrame).
// Every kit part then defaults to it; a part's own `pal` or `color` option still wins.
let CURRENT = PALETTES.dark;
export function usePalette(p) {
  const next = typeof p === 'string' ? PALETTES[p] : p;
  if (!next) throw new Error(`palette "${p}" does not exist; use one of ${Object.keys(PALETTES).join(', ')}`);
  CURRENT = next;
  return CURRENT;
}
export const palette = () => CURRENT;
// True for a palette with a light background.
export const isLight = (pal) => { const n = parseInt(pal.bg.slice(1, 7), 16); return ((n >> 16) * 0.3 + ((n >> 8) & 255) * 0.59 + (n & 255) * 0.11) > 128; };

export const SANS = '"Segoe UI", system-ui, sans-serif';
export const MONO = 'Consolas, "Cascadia Mono", monospace';

// Four sizes and a mono size. Do not invent others.
export const TYPE = {
  title: { size: 64, weight: 700 },
  heading: { size: 44, weight: 600 },
  body: { size: 30, weight: 400 },
  label: { size: 22, weight: 600 },
  mono: { size: 24, weight: 400, mono: true },
};

// A CSS font string for a TYPE role ('title', 'body', ...) or a size in px.
export function font(role = 'body', weight) {
  const r = typeof role === 'number' ? { size: role, weight: 400 } : TYPE[role] || TYPE.body;
  return `${weight ?? r.weight} ${r.size}px ${r.mono ? MONO : SANS}`;
}
export const sizeOf = (role) => (typeof role === 'number' ? role : (TYPE[role] || TYPE.body).size);

// A colour with an opacity: alpha('#4aa8ff', 0.3) -> 'rgba(74, 168, 255, 0.3)'.
export function alpha(hex, a) {
  const h = hex.replace('#', '');
  const n = parseInt(h.length === 3 ? h.split('').map((c) => c + c).join('') : h.slice(0, 6), 16);
  const k = Math.max(0, Math.min(1, a));
  return `rgba(${(n >> 16) & 255}, ${(n >> 8) & 255}, ${n & 255}, ${Math.round(k * 1000) / 1000})`;
}

// Colours as [r, g, b, a] (from '#rrggbb', '#rgb' or 'rgba(...)'), mixed and compared as the film test does.
function rgba(c) {
  if (Array.isArray(c)) return [c[0], c[1], c[2], c[3] ?? 1];
  const s = String(c).trim();
  const m = s.match(/^rgba?\(([^)]*)\)$/i);
  if (m) { const p = m[1].split(/[\s,/]+/).filter(Boolean).map(parseFloat); return [p[0], p[1], p[2], p[3] ?? 1]; }
  let h = s.replace('#', '');
  if (h.length === 3) h = h.split('').map((x) => x + x).join('');
  const n = parseInt(h.slice(0, 6), 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255, h.length === 8 ? parseInt(h.slice(6), 16) / 255 : 1];
}
const hex2 = (v) => Math.round(Math.max(0, Math.min(255, v))).toString(16).padStart(2, '0');
// The solid colour you see where colour `top` (any opacity) lies over solid colour `base`: flat(alpha(accent, .2), pal.surface).
export function flat(top, base) {
  const t = rgba(top), b = rgba(base);
  return `#${[0, 1, 2].map((i) => hex2(b[i] + (t[i] - b[i]) * t[3])).join('')}`;
}
function luminance(c) {
  const v = rgba(c).slice(0, 3).map((x) => { const y = x / 255; return y <= 0.03928 ? y / 12.92 : Math.pow((y + 0.055) / 1.055, 2.4); });
  return 0.2126 * v[0] + 0.7152 * v[1] + 0.0722 * v[2];
}
// The contrast ratio of two solid colours, 1 to 21. The film test wants 3 for text of 22 px and up, 4.5 below.
export function contrast(a, b) {
  const [x, y] = [luminance(a), luminance(b)].sort((p, q) => q - p);
  return (x + 0.05) / (y + 0.05);
}
// A text colour that reads on solid `fill`: `want` if it has a contrast of at least `min` there, else the palette's
// text or background colour, whichever stands out more. The kit's parts choose their text colours with it.
export function readable(want, fill, { pal = CURRENT, min = 4.5 } = {}) {
  if (typeof want !== 'string' || typeof fill !== 'string') return want;   // gradients: the caller's choice
  const solid = flat(fill, pal.bg);
  if (contrast(flat(want, solid), solid) >= min) return want;
  return contrast(pal.text, solid) >= contrast(pal.bg, solid) ? pal.text : pal.bg;
}
