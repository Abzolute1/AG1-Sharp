---
name: code-to-video
description: Makes a short video (10 to 60 seconds) as code, every frame drawn by a JavaScript function on a canvas, with a storyboard, tests and a look at the frames before it is called done.
when_to_use: When someone asks for a video, a film, a short clip, an animation, a title sequence, an intro, an explainer, an animated diagram, motion graphics, or says "animate this" or "make a video about".
argument-hint: what the film is about, and how long
---

# Make a film as code (a test fixture of the bundled skill's shape)

The film: $ARGUMENTS

## 1. Copy the starter files

The skill's files are in `${CLAUDE_SKILL_DIR}`. Copy its `starter` folder into the workspace with this exact shell
command:

```powershell
Copy-Item -Path '${CLAUDE_SKILL_DIR}\starter\*' -Destination $PWD.ProviderPath -Recurse -Force
```

## 2. Build the film to the contract, test it, and look at its frames.
