// One line per item (SPEC.md, board).
export function summary(items) {
  return items.map((item) => {
    let line = item.name;
    if (item.tags.length > 0) line += ` [${item.tags.join(', ')}]`;
    if (item.priority === 'high') line += ' !';
    return line;
  });
}
