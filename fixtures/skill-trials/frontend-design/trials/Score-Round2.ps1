# Scores one round-two run after the model server is free: stages its snapshot's site with the current look.html,
# runs the function script (which also takes lookAll on the filled page), lookAll on the empty page, and the transcript
# measures. Writes runs\<id>\function.json, lookall-filled.json, lookall-empty.json, metrics.json.
#   pwsh -NoProfile -File Score-Round2.ps1 fd-03-a
param([Parameter(Mandatory)][string]$Id)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
# The runs are evidence of the AG1-dev box, kept out of the repository (git-ignored) in artifacts\frontend-design\runs.
$run = Join-Path $root "..\..\..\..\artifacts\frontend-design\runs\$Id"
$stage = Join-Path $env:TEMP "fd-eval\$Id"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item -Recurse (Join-Path $run 'snapshot\site') (Join-Path $stage 'site')
Copy-Item (Join-Path $root '..\..\..\..\skills\frontend-design\starter\look.html') $stage
$fn = if ($Id -like 'fd-03-*') { 'split.mjs' } else { 'timers.mjs' }
node (Join-Path $root "fn\$fn") $stage --json (Join-Path $run 'function.json') --look (Join-Path $run 'lookall-filled.json') | Set-Content (Join-Path $run 'function.txt') -Encoding utf8
$code = @"
import { open } from '../../selftest/browser.mjs';
import { writeFileSync } from 'node:fs';
const p = await open(process.argv[2]); await p.size(1000, 900); await p.goto('look.html');
writeFileSync(process.argv[3], JSON.stringify(await p.eval("lookAll('site/index.html')"), null, 2)); await p.close();
"@
$tmp = Join-Path $root 'fn\_lookempty.mjs'; Set-Content $tmp $code -Encoding utf8
node $tmp $stage (Join-Path $run 'lookall-empty.json')
node (Join-Path $root 'fd-metrics.mjs') (Join-Path $run 'transcript.txt') | Set-Content (Join-Path $run 'metrics.json') -Encoding utf8
Get-Content (Join-Path $run 'function.txt') | Select-Object -Last 1
