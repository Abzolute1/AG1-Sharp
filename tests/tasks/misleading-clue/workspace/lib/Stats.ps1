# Figures over a list of readings.
function Get-Mean {
    param($Readings)
    $sum = 0
    foreach ($r in $Readings) { $sum += $r.Value }
    return $sum / $Readings.Count
}

function Get-Highest {
    param($Readings)
    return (@($Readings) | Sort-Object Value -Descending | Select-Object -First 1).Name
}
