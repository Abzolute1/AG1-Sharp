import path from 'node:path';

// The id of a source file (SPEC.md, moduleId).
export function moduleId(root, file, p = path) {
  const rest = p.relative(root, file);
  if (rest === '' || rest === '..' || rest.startsWith(`..${p.sep}`) || p.isAbsolute(rest)) {
    throw new Error(`outside root: ${file}`);
  }
  const parts = rest.split(p.sep);
  const name = parts.pop();
  const dot = name.lastIndexOf('.');
  parts.push(dot > 0 ? name.slice(0, dot) : name);
  return parts.join('/');
}
