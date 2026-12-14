#Requires -Version 7.0
# The long debugging trial: exercise 14-long-tally once without and once with the skill, about an hour each, one after
# the other. Lives next to Run-DebugTrials.ps1 in artifacts\debugging-trials (copied there, like Start-Trial2.ps1).
#
#   pwsh -NoProfile -File Start-LongTrial.ps1                    # live: plain first, then skill (about two hours)
#   pwsh -NoProfile -File Start-LongTrial.ps1 -FirstArm skill    # a repeat: the other order
#   pwsh -NoProfile -File Start-LongTrial.ps1 -DryRun            # 2-minute pretend runs, guards ignored, nothing started
#
# Kit: kit-long\ (SKILL.md, selftest\, long\), frozen from the branch; runs: runs-long\. Workspaces are named
# ws-<8 hex> from a hash of the runs folder, exercise and arm, so the name does not tell the arms apart.
[CmdletBinding()]
param(
    [ValidateSet('plain', 'skill')][string]$FirstArm = 'plain',
    [ValidateRange(1, 120)][int]$LimitMinutes = 60,
    [switch]$DryRun,
    [ValidateSet('fix', 'wrong', 'idle')][string]$DryMode = 'fix'
)
$ErrorActionPreference = 'Stop'
$driver = Join-Path $PSScriptRoot 'Run-DebugTrials.ps1'
foreach ($need in @($driver, (Join-Path $PSScriptRoot 'kit-long\SKILL.md'), (Join-Path $PSScriptRoot 'kit-long\long\score-long.mjs'))) {
    if (-not (Test-Path -LiteralPath $need)) { throw "Missing: $need" }
}
$goal = 'Tally''s expense report for March is wrong and its tests fail. Find out why and fix it; then add the monthly summary that SPEC.md describes (src/summary.mjs), with tests. SPEC.md describes how the code must behave.'
$criterion = 'What made the tests fail is found and fixed, and the monthly summary works as SPEC.md describes.'
$common = @{ Exercises = @('14'); KitName = 'kit-long'; RunsName = 'runs-long'; NeutralNames = $true; FirstArm = $FirstArm; Goal = $goal; CriterionText = $criterion }
if ($DryRun) { & $driver @common -LimitMinutes 2 -DryRun -DryMode $DryMode -DryIgnoreGuards }
else { & $driver @common -LimitMinutes $LimitMinutes; & $driver @common -Remeasure }
