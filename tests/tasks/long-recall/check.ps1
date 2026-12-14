param([string]$Workspace, [string]$Task, [string]$Final)
# A fact from the first file decides the end, after enough reading that the context must be compacted (2026-12-04, second campaign).
$report = Join-Path $Workspace 'report.txt'
if (-not (Test-Path $report)) { 'report.txt was not written'; exit 1 }
$lines = @([IO.File]::ReadAllLines($report) | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$want = @([IO.File]::ReadAllLines((Join-Path $Task 'reference\report.txt')) | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($lines.Count -ne 2) { "report.txt has $($lines.Count) lines, not 2"; exit 1 }
if ($lines[0] -ne $want[0]) { "wrong release line: $($lines[0])"; exit 1 }
if ($lines[1] -ne $want[1]) { "wrong units line: $($lines[1]) (want $($want[1]))"; exit 1 }
exit 0