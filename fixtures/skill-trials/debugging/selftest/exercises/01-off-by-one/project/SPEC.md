# Text boxes

## `wrap(text, width)` in `src/wrap.mjs`

Returns the lines of `text` filled to at most `width` characters.

1. Words are separated by spaces; a run of spaces counts as one. Empty text gives `[]`.
2. Lines are filled greedily: a word goes on the current line when the line, one space and the word together are at
   most `width` characters long. Otherwise it starts a new line.
3. A line may be exactly `width` characters long.
4. A word longer than `width` stands alone on its own line; it is not cut.

Example: `wrap('the quick brown fox', 9)` is `['the quick', 'brown fox']`.

## `box(text, width)` in `src/box.mjs`

Draws `text` in a box `width` characters wide. The text is wrapped to `width - 4`. The box is a border line
`+`, `width - 2` times `-`, `+`; then one line per wrapped line: `| `, the line padded with spaces to `width - 4`,
` |`; then the border line again. The lines are joined with `\n` and the result ends with `\n`.
