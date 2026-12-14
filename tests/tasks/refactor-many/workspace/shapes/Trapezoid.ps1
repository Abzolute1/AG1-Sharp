# The area of a trapezoid with parallel sides a and b and height h, rounded to two decimals, halves away from zero.
function Get-TrapezoidArea {
    param([double]$A, [double]$B, [double]$Height)
    $area = ($A + $B) * $Height / 2
    return [math]::Round($area, 2, [MidpointRounding]::AwayFromZero)
}
