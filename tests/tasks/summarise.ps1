<#
.SYNOPSIS
Puts the runs of one or two task-set names side by side (design spec 10.8 point 4): per task, passes out of the runs, how the turns
ended, and the medians of requests, tool calls, failed calls, tokens out, largest request and wall time.

.EXAMPLE
powershell -File tests/tasks/summarise.ps1 -Name qwen36-before
powershell -File tests/tasks/summarise.ps1 -Name qwen36-before -Against qwen4-before
#>
param([Parameter(Mandatory = $true)][string]$Name, [string]$Against, [string]$Artifacts)
Set-StrictMode -Version 2
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
# Where artifacts\tasks lies, when not in this tree (as run-tasks.ps1 -Artifacts).
if (-not $Artifacts) { $Artifacts = Join-Path $repo 'artifacts' }

function Get-Median([double[]]$values) {
    if (-not $values -or $values.Count -eq 0) { return 0 }
    $s = @($values | Sort-Object)
    if ($s.Count % 2) { return $s[[int][math]::Floor($s.Count / 2)] }
    return ($s[$s.Count / 2 - 1] + $s[$s.Count / 2]) / 2
}

function Get-Rows([string]$run) {
    $docs = @(Get-ChildItem (Join-Path $Artifacts "tasks\$run") -Directory -Filter 'run-*' | ForEach-Object { Join-Path $_.FullName 'results.json' } | Where-Object { Test-Path $_ } | ForEach-Object { Get-Content $_ -Raw | ConvertFrom-Json })
    $all = @($docs | ForEach-Object { $_.tasks })
    foreach ($group in ($all | Group-Object task | Sort-Object Name)) {
        $g = @($group.Group)
        [pscustomobject][ordered]@{
            task = $group.Name
            passed = '{0}/{1}' -f @($g | Where-Object passed).Count, $g.Count
            ended = (($g | ForEach-Object { $_.ended }) -join ',')
            requests = Get-Median ($g | ForEach-Object { $_.requests })
            calls = Get-Median ($g | ForEach-Object { ($_.toolCalls.PSObject.Properties | ForEach-Object { $_.Value } | Measure-Object -Sum).Sum })
            failed = Get-Median ($g | ForEach-Object { ($_.failedByCode.PSObject.Properties | ForEach-Object { $_.Value } | Measure-Object -Sum).Sum })
            tokensOut = Get-Median ($g | ForEach-Object { $_.tokensOut })
            largest = Get-Median ($g | ForEach-Object { $_.largestRequest })
            wall = Get-Median ($g | ForEach-Object { $_.wallSeconds })
        }
    }
}

$a = @(Get-Rows $Name)
if (-not $Against) { $a | Format-Table -AutoSize | Out-String -Width 200; return }
$b = @(Get-Rows $Against)
$side = foreach ($row in $a) {
    $other = $b | Where-Object task -eq $row.task
    [pscustomobject][ordered]@{
        task = $row.task; passed = "$($row.passed) | $(if ($other) { $other.passed })"
        requests = "$($row.requests) | $(if ($other) { $other.requests })"; calls = "$($row.calls) | $(if ($other) { $other.calls })"; failed = "$($row.failed) | $(if ($other) { $other.failed })"
        tokensOut = "$($row.tokensOut) | $(if ($other) { $other.tokensOut })"; wall = "$($row.wall) | $(if ($other) { $other.wall })"
    }
}
$side | Format-Table -AutoSize | Out-String -Width 200
