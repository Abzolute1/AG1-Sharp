// three.js r170 (film/kit/three/three.module.js, unmodified, MIT licence beside it), loaded with a seeded
// Math.random (see seed-begin.mjs). The order of these three imports matters: modules run in the order imported.
import './seed-begin.mjs';
import * as THREE from '../three/three.module.js';
import './seed-end.mjs';
import { rng } from '../time.mjs';

export { THREE };

// Runs fn with a seeded Math.random in place, for code that makes three.js objects (each takes an id from it).
export function seeded(fn, seed = 170) {
  const before = Math.random;
  Math.random = rng(seed);
  try { return fn(); } finally { Math.random = before; }
}
