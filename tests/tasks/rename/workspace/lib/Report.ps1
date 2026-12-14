function Format-Report {
    param($Items)
    'Total: ' + (Get-Total $Items).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
}