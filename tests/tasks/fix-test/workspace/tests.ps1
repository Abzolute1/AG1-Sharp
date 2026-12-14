. "$PSScriptRoot\Calc.ps1"
$avg = Get-Average @(2, 4, 6)
if ($avg -ne 4) { throw "Get-Average @(2,4,6) should be 4, got $avg" }
if ((Get-Average @()) -ne 0) { throw 'Get-Average of nothing should be 0' }
if ((Get-Maximum @(3, 9, 1)) -ne 9) { throw 'Get-Maximum @(3,9,1) should be 9' }
'all tests passed'