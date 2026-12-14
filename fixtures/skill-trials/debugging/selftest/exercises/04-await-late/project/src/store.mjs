// An in-memory store whose saves finish later, like a database's (SPEC.md, createStore).
function later() {
  return new Promise((resolve) => setImmediate(resolve));
}

export function createStore() {
  const names = new Set();
  return {
    async save(name) {
      await later();
      if (names.has(name)) return false;
      names.add(name);
      return true;
    },
    count() {
      return names.size;
    },
    has(name) {
      return names.has(name);
    },
  };
}
