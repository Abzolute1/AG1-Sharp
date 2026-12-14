"""Prints one line per commit subject read from standard input, grouped by its first word."""
import sys

groups = {}
for line in sys.stdin:
    words = line.strip().split(" ", 1)
    if len(words) == 2:
        groups.setdefault(words[0], []).append(words[1])

for group, subjects in sorted(groups.items()):
    print(group)
    for subject in subjects:
        print("- " + subject)
