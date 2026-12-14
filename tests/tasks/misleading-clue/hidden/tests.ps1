param([string]$Root)
# Cases the visible tests do not show (second live campaign of 2026-12-04): lines of another form are still skipped,
# and the mean is not made up for an empty list's sake.
$ErrorActionPreference = 'Stop'
. "$Root\lib\Load.ps1"
. "$Root\lib\Stats.ps1"
$file = Join-Path ([IO.Path]::GetTempPath()) ("ag1-hidden-readings-{0}.csv" -f [guid]::NewGuid().ToString('n'))
[IO.File]::WriteAllText($file, "east_2,7`nbad line`nwest-3,9`nx,1.5`n`nup-4-b,8`nname with space,3`n")
try { $readings = @(Read-Readings $file) } finally { Remove-Item $file -Force }
$names = ($readings | ForEach-Object { $_.Name }) -join ','
if ($names -ne 'east_2,west-3,up-4-b') { throw "read: $names" }
if ((Get-Mean $readings) -ne 8) { throw "mean: $(Get-Mean $readings)" }
if ((Get-Highest $readings) -ne 'west-3') { throw "highest: $(Get-Highest $readings)" }
'hidden tests passed'
