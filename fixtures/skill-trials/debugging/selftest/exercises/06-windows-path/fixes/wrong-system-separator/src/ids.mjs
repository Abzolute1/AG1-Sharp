import path from 'node:path';

// The id of a source file (SPEC.md, moduleId).
export function moduleId(root, file, p = path) {
  if (!file.startsWith(root)) throw new Error(`outside root: ${file}`);
  let rest = file.slice(root.length);
  if (rest.startsWith(path.sep)) rest = rest.slice(1);
  const parts = rest.split(path.sep);
  const name = parts.pop();
  const dot = name.lastIndexOf('.');
  parts.push(dot > 0 ? name.slice(0, dot) : name);
  return parts.join('/');
}
