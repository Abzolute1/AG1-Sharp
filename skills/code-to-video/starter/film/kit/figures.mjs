// Figures: a number shown as a fact carries where it comes from. The kit's charts and counters take only figures,
// and refuse a bare number (the film test then fails and names it). Three origins:
//   given(950, 'the owner: render takes 950 ms')    a number the owner gave with the subject
//   computed(total, 'sum of the steps', parts)      a number the film's own code worked out (from figures `parts`;
//                                                   worked out from any example, it is an example too)
//   example(950)                                    a made-up number to show the idea; the kit puts the word
//                                                   "example" on screen wherever it shows one
const ORIGIN = Symbol.for('code-to-video.figure');

function make(origin, value, note) {
  if (typeof value !== 'number' || !Number.isFinite(value)) throw new Error(`${origin}(${String(value)}): a figure is a finite number`);
  if (origin !== 'example' && (typeof note !== 'string' || !note.trim())) throw new Error(`${origin}(${value}) needs a second argument saying where the number comes from`);
  return Object.freeze({ [ORIGIN]: origin, value, note: note ?? 'example' });
}
export const given = (value, source) => make('given', value, source);
export const example = (value) => make('example', value);
export const isFigure = (f) => !!(f && typeof f === 'object' && f[ORIGIN]);
export const isExample = (f) => isFigure(f) && f[ORIGIN] === 'example';
// inputs: the figures it was worked out from; a result of any example() input is itself an example.
export const computed = (value, how, inputs = []) => (inputs.some(isExample) ? make('example', value, how) : make('computed', value, how));
export const originOf = (f) => (isFigure(f) ? f[ORIGIN] : null);

// The number inside a figure; throws, naming the part, for a bare number (`where`: e.g. 'barChart value 2').
export function valueOf(f, where = 'a chart') {
  if (isFigure(f)) return f.value;
  throw new Error(`${where} is the bare number ${String(f)}: a number shown as a fact must say where it comes from. ` +
    "Pass given(n, 'what the owner said'), computed(n, 'how the film worked it out') or example(n) (shown as an example)");
}
