# Tally

A small calculator library with a command-line front end. It exists to give the
AG1 Sharp tests a workspace that looks like a real repository: a few source
files, tests, documentation and a build script.

## Layout

- `src/app` - the command-line program
- `src/lib` - helpers shared by the program and the tests
- `tests` - unit tests and their data
- `docs` - the user guide and the change log
- `scripts` - build helpers

## Build

    pwsh scripts/build.ps1

## Status

The parser handles the four basic operations. Parentheses are planned for 0.3.
