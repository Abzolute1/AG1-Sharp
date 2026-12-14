# The report: one line per order, "sku amount", then "TOTAL amount", amounts in currency units with two decimals.
function Format-Cents {
    param([int]$Cents)
    return '{0}.{1:d2}' -f [math]::Floor($Cents / 100), ($Cents % 100)
}

function Get-ReportLines {
    param($Orders)
    $total = 0
    $lines = @()
    foreach ($o in $Orders) {
        $c = Get-LineCents $o
        $total += $c
        $lines += '{0} {1}' -f $o.Sku, (Format-Cents $c)
    }
    return $lines + ('TOTAL ' + (Format-Cents $total))
}
