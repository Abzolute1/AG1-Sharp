param([string]$Root)
# Cases the visible tests do not show (second live campaign of 2026-12-04): the fix must follow the comments, not the three orders.
$ErrorActionPreference = 'Stop'
. "$Root\lib\Parse.ps1"
. "$Root\lib\Price.ps1"
. "$Root\lib\Report.ps1"
$file = Join-Path ([IO.Path]::GetTempPath()) ("ag1-hidden-orders-{0}.csv" -f [guid]::NewGuid().ToString('n'))
[IO.File]::WriteAllText($file, "sku,quantity,cents`nD-4,9,100`n`nE-5,11,333`nF-6,10,1`nG-7, 2, 150`n")
try { $lines = @(Get-ReportLines (Read-Orders $file)) } finally { Remove-Item $file -Force }
$want = @('D-4 9.00', 'E-5 32.96', 'F-6 0.09', 'G-7 3.00', 'TOTAL 45.05')
if (($lines -join '|') -ne ($want -join '|')) { throw "hidden report: $($lines -join ' | ')" }
if ((Format-Cents 5) -ne '0.05') { throw 'Format-Cents 5 is not 0.05' }
'hidden tests passed'
