// The kit's 3D layer: import it beside the 2D kit, for example
//   import { stage3d, film3d, shape, part, group, slide, orbit, label } from './kit/3d.mjs';
// KIT.md ("3D") lists every function with its units and defaults. A film never touches three.js itself: the stage
// projects, sorts, lights and shades; the film says what the parts are, where they go and when.
export { shape, part, group, MATERIALS, MATERIAL_NAMES, materialOf } from './3d/parts.mjs';
export { place, slide, drop, hinge, motion, assemble, explode, orbit, dolly, lookAt, cut, dropHeight } from './3d/motion.mjs';
export { stage3d, film3d, label, labelSeconds, subtitle, stages, convexHull, stageColours } from './3d/stage.mjs';
