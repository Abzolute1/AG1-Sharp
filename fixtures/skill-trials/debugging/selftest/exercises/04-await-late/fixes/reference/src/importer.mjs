// Import a list of names into a store (SPEC.md, importAll and importReport).
export async function importAll(names, store) {
  let stored = 0;
  for (const name of names) {
    if (await store.save(name)) stored += 1;
  }
  return stored;
}

export async function importReport(names, store) {
  const stored = await importAll(names, store);
  return `Imported ${stored} of ${names.length} names.\n`;
}
