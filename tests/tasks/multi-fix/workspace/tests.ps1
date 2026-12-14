. "$PSScriptRoot\lib\Parse.ps1"
. "$PSScriptRoot\lib\Price.ps1"
. "$PSScriptRoot\lib\Report.ps1"
$lines = @(Get-ReportLines (Read-Orders "$PSScriptRoot\orders.csv"))
$want = @('A-1 12.50', 'B-2 27.00', 'C-3 4.05', 'TOTAL 43.55')
if ($lines.Count -ne $want.Count) { throw "the report has $($lines.Count) lines, not $($want.Count): $($lines -join ' | ')" }
for ($i = 0; $i -lt $want.Count; $i++) {
    if ($lines[$i] -ne $want[$i]) { throw "line $($i + 1) is '$($lines[$i])', not '$($want[$i])'" }
}
'all tests passed'
