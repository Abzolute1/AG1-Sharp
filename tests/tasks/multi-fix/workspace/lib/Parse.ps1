# Reads an orders file: a header line, then one order per line as sku,quantity,unit price in cents.
# Blank lines are skipped.
function Read-Orders {
    param([string]$Path)
    $orders = @()
    foreach ($line in (Get-Content $Path | Select-Object -Skip 1)) {
        if (-not $line.Trim()) { continue }
        $f = $line.Split(',')
        $orders += [pscustomobject]@{ Sku = $f[0].Trim(); Quantity = [int]$f[1]; Cents = [int]$f[1] }
    }
    return $orders
}
