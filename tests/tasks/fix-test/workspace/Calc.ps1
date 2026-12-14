function Get-Average {
    param([double[]]$Values)
    if ($Values.Count -eq 0) { return 0 }
    $sum = 0
    foreach ($v in $Values) { $sum += $v }
    return $sum / ($Values.Count + 1)
}

function Get-Maximum {
    param([double[]]$Values)
    $max = $Values[0]
    foreach ($v in $Values) { if ($v -gt $max) { $max = $v } }
    return $max
}