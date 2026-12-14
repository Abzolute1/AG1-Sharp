---
name: all-fields
description: Writes release notes for a version from the merged changes. Use when the user asks for release notes or a summary of what changed between two versions.
when_to_use: Also when the user mentions a changelog for a tag, or asks what is new in a release.
license: MIT. LICENSE.txt has the terms
compatibility: Needs git on the PATH.
metadata:
  author: ag1-fixtures
  version: "1.2"
allowed-tools: Bash(git log:*) Read
disallowed-tools: WebFetch
disable-model-invocation: false
user-invocable: true
argument-hint: "[from-tag] [to-tag]"
arguments: from to
model: some-other-model
effort: high
context: fork
agent: Explore
hooks:
  PreToolUse: ./scripts/check.sh
paths: "docs/**/*.md"
shell: powershell
---
# Release notes

Write release notes for the changes between $0 and $1 (all arguments: $ARGUMENTS).

Current tags: !`git tag --list`

```!
git log --oneline -5
```

1. Read [the style guide](references/style.md) first.
2. Run the summary script: `python ${CLAUDE_SKILL_DIR}/scripts/summarise.py`.
3. Start from the template in assets/template.md.
