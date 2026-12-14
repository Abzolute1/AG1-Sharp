# To-do items

## `src/items.mjs`

1. `makeItem(name, options)` returns a new item `{ name, tags, priority }`. `options` may give `tags` and
   `priority`; when not given, `tags` is an empty list and `priority` is `'normal'` (`DEFAULTS` in
   `src/defaults.mjs`).
2. Every item owns its own `tags` list: changing the tags of one item never changes another item or `DEFAULTS`.
3. `addTag(item, tag)` adds `tag` to the item's tags unless it is already there, and returns the item.
4. `removeTag(item, tag)` removes `tag` from the item's tags if it is there, and returns the item.

## `src/board.mjs`

`summary(items)` gives one line per item, in the order given: the name, then ` [` and the tags joined with `, ` and
`]` when the item has tags, then ` !` when the priority is `'high'`.
