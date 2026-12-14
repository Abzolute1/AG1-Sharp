# The area of a circular sector of radius r and angle t in radians, rounded to two decimals, halves away from zero.
function Get-SectorArea {
    param([double]$Radius, [double]$Angle)
    $area = $Radius * $Radius * $Angle / 2
    return [math]::Round($area, 2, [MidpointRounding]::AwayFromZero)
}
