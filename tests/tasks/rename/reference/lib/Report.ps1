function Format-Report {
    param($Items)
    'Total: ' + (Get-OrderTotal $Items).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
}