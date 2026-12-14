# The area of a triangle of base b and height h, rounded to two decimals, halves away from zero.
function Get-TriangleArea {
    param([double]$Base, [double]$Height)
    $area = $Base * $Height / 2
    return [math]::Round($area, 2, [MidpointRounding]::AwayFromZero)
}
