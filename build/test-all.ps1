<#
.SYNOPSIS
Runs every test project, the way a full verification outside the gate does, without measuring a budget under load.

.DESCRIPTION
design spec §10.6 measures its performance budgets on the reference machine. Running every test project at once
loads that machine with eleven other test processes, and a wall-clock budget measured then measures the load, not
the code (seen on 2026-11-18: the context compile's median at 59 and 83 ms against 50 ms under that load, and
6.1 ms on its own in the budget phase, artifacts/perf/P4-context.txt). So the run has two phases: every test that is not a budget (trait Measure=Budget), all projects at once; then
the budget tests, one project at a time, with nothing else running. The gate already runs each project on its own,
so it measures the budgets the same way; this script changes nothing it checks. Every test still runs, and a
failure in either phase fails the run.
#>
param(
    [string] $Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

dotnet build Ag1.slnx -c $Configuration
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet test Ag1.slnx -c $Configuration --no-build -- --filter-not-trait 'Measure=Budget'
$parallel = $LASTEXITCODE

# One test module at a time; a project without a budget test runs none, which is not a failure (exit code 8).
dotnet test Ag1.slnx -c $Configuration --no-build --max-parallel-test-modules 1 -- --filter-trait 'Measure=Budget' --ignore-exit-code 8
$budgets = $LASTEXITCODE

if ($parallel -ne 0) { exit $parallel }
exit $budgets
