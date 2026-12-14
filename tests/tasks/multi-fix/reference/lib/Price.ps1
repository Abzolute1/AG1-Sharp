# The price of one order line in cents. A line of 10 or more items gets 10 percent off, rounded down to whole cents.
function Get-LineCents {
    param($Order)
    $cents = $Order.Quantity * $Order.Cents
    if ($Order.Quantity -ge 10) { $cents = [math]::Floor($cents * 9 / 10) }
    return [int]$cents
}
