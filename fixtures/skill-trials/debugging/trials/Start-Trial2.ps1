#Requires -Version 7.0
# Trial 2 of the debugging skill: the hard exercises 11, 12 and 13, plain and skill, alternating which arm goes first
# (11 plain first, 12 skill first, 13 plain first), 10 minutes each, the skill copy frozen in kit2\ (its commit is in
# kit2\FROZEN-FROM.txt), runs in runs2\. Runs from the trial folder next to Run-DebugTrials.ps1. Start only when the GPU is free.
#   pwsh -NoProfile -File Start-Trial2.ps1            # live, then the measures read again from the records
#   pwsh -NoProfile -File Start-Trial2.ps1 -DryRun    # nothing started, 1-minute runs, guards logged but ignored
param([switch]$DryRun)
$ErrorActionPreference = 'Stop'
$driver = Join-Path $PSScriptRoot 'Run-DebugTrials.ps1'
if ($DryRun) {
    & $driver -Exercises '11,12,13' -LimitMinutes 1 -KitName kit2 -RunsName runs2 -DryRun -DryIgnoreGuards -DryMode fix
}
else {
    & $driver -Exercises '11,12,13' -LimitMinutes 10 -KitName kit2 -RunsName runs2
    & $driver -KitName kit2 -RunsName runs2 -Remeasure
}
