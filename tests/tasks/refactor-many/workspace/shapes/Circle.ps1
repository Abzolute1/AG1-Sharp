# The area of a circle of radius r, rounded to two decimals, halves away from zero.
function Get-CircleArea {
    param([double]$Radius)
    $area = [math]::PI * $Radius * $Radius
    return [math]::Round($area, 2, [MidpointRounding]::AwayFromZero)
}
