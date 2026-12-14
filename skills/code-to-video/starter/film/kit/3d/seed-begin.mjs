// three.js calls Math.random only to make object ids (uuids), and it makes a few objects while it loads. The film
// must not read Math.random (CONTRACT.md rule 2), so three.mjs imports this module just before three.js and
// seed-end.mjs just after it: three.js loads with a seeded source in place of Math.random, and its ids are the same
// on every run. Nothing in a picture depends on them.
import { rng } from '../time.mjs';

export const saved = { random: null };
saved.random = Math.random;
Math.random = rng(1170);
