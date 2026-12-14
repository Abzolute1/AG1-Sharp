param([string]$Workspace, [string]$Task, [string]$Final)
$rows = @(Import-Csv (Join-Path $Workspace 'prices.csv'))
$want = [ordered]@{ apple = 1.20; pear = 3.10; plum = 0.90; fig = 4.00; grape = 2.10; kiwi = 0.75 }
if ($rows.Count -ne 6) { "prices.csv has $($rows.Count) rows, not 6"; exit 1 }
foreach ($k in $want.Keys) {
    $row = @($rows | Where-Object { $_.name -eq $k })
    if ($row.Count -ne 1 -or [math]::Abs([double]::Parse($row[0].price, [Globalization.CultureInfo]::InvariantCulture) - $want[$k]) -gt 0.001) { "row $k wrong"; exit 1 }
}
exit 0