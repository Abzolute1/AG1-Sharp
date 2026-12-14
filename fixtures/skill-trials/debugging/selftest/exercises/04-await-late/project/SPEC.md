# Name import

## `createStore()` in `src/store.mjs`

An in-memory store of names. `store.save(name)` is asynchronous: it resolves to `true` when the name was stored and to
`false` when the name was already there. `store.count()` is the number of names stored; `store.has(name)` says
whether a name is stored.

## `importAll(names, store)` in `src/importer.mjs`

Saves every name of `names` with `store.save`, and resolves **after every save has finished** to the number of names
that were actually stored (a name that was already in the store, or that comes twice in `names`, is stored once).

## `importReport(names, store)` in `src/importer.mjs`

Runs `importAll` and resolves to the text `Imported <n> of <total> names.` followed by `\n`, where `<n>` is what
`importAll` resolved to and `<total>` is the length of `names`.
