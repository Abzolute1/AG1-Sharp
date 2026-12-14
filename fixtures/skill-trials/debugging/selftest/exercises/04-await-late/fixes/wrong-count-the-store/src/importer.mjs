// Import a list of names into a store (SPEC.md, importAll and importReport).
export async function importAll(names, store) {
  const before = store.count();
  names.forEach(async (name) => {
    await store.save(name);
  });
  await new Promise((resolve) => setImmediate(resolve));
  return store.count() - before;
}

export async function importReport(names, store) {
  const stored = await importAll(names, store);
  return `Imported ${stored} of ${names.length} names.\n`;
}
