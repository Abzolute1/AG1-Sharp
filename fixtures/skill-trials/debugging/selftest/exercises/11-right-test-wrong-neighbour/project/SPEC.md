# Slugs

## `slugify(title)` in `src/slug.mjs`

Turns a title into the slug used in page addresses.

1. A letter with an accent is written without it: `é` becomes `e`, `û` becomes `u`.
2. Upper-case letters become lower-case.
3. Every run of characters other than `a` to `z` and `0` to `9` becomes one `-`.
4. A slug never starts or ends with `-`.

Example: `slugify('Crème brûlée')` is `'creme-brulee'`.

## `uniqueSlug(title, taken)` in `src/slug.mjs`

The slug of `title`. When that slug is in the set `taken`, `-2` is added to it; when that is taken too, `-3`, and so
on: the first one not in `taken`.
