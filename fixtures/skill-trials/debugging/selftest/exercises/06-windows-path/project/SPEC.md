# Module ids

## `moduleId(root, file, p)` in `src/ids.mjs`

The id of a source file is its path relative to the project root, with `/` between the parts on every operating
system, and without the file's last extension.

1. `root` and `file` are absolute paths of the system the code runs on; `root` may end with a separator.
2. `p` is the path module to use; when not given it is `node:path` (the system's own).
3. A file that is not inside `root` throws an `Error` with the message `outside root: <file>`.

Examples: on Windows, `moduleId('C:\\proj', 'C:\\proj\\src\\util\\text.mjs')` is `'src/util/text'`; on Linux,
`moduleId('/proj/', '/proj/src/main.test.mjs')` is `'src/main.test'`.

## `dependencyList(root, files)` in `src/deps.mjs`

`files` maps each absolute file path to the absolute paths it imports. The result is one line per file, sorted by
id: the file's id, ` -> `, and the ids it imports sorted and joined with `, ` (or `(none)`).
