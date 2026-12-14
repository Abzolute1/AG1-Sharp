import { DEFAULTS } from './defaults.mjs';

export function makeItem(name, options = {}) {
  return { ...DEFAULTS, ...options, name };
}

export function addTag(item, tag) {
  if (!item.tags.includes(tag)) item.tags = [...item.tags, tag];
  return item;
}

export function removeTag(item, tag) {
  const at = item.tags.indexOf(tag);
  if (at >= 0) item.tags.splice(at, 1);
  return item;
}
