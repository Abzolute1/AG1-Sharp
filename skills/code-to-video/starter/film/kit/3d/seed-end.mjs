// Puts Math.random back after three.js has loaded (see seed-begin.mjs).
import { saved } from './seed-begin.mjs';

Math.random = saved.random;
saved.random = null;
