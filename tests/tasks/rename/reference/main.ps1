. "$PSScriptRoot\lib\Orders.ps1"
. "$PSScriptRoot\lib\Report.ps1"
$items = @([pscustomobject]@{ Price = 2.5 }, [pscustomobject]@{ Price = 4 })
Format-Report $items
'Direct: ' + (Get-OrderTotal $items)