import { moduleId } from './ids.mjs';

// One line per file: its id and the ids it imports (SPEC.md, dependencyList).
export function dependencyList(root, files) {
  const lines = [];
  for (const [file, imports] of Object.entries(files)) {
    const targets = imports.map((target) => moduleId(root, target)).sort();
    lines.push({ id: moduleId(root, file), text: targets.length > 0 ? targets.join(', ') : '(none)' });
  }
  lines.sort((a, b) => (a.id < b.id ? -1 : a.id > b.id ? 1 : 0));
  return lines.map((line) => `${line.id} -> ${line.text}`);
}
