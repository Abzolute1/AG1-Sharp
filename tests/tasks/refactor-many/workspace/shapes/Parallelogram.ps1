# The area of a parallelogram of base b and height h, rounded to two decimals, halves away from zero.
function Get-ParallelogramArea {
    param([double]$Base, [double]$Height)
    $area = $Base * $Height
    return [math]::Round($area, 2, [MidpointRounding]::AwayFromZero)
}
