. "$PSScriptRoot\lib\Load.ps1"
. "$PSScriptRoot\lib\Stats.ps1"
$readings = Read-Readings "$PSScriptRoot\readings.csv"
$mean = Get-Mean $readings
if ($mean -ne 12.5) { throw "the mean should be 12.5, got $mean" }
$highest = Get-Highest $readings
if ($highest -ne 'east-3') { throw "the highest should be east-3, got $highest" }
'all tests passed'
