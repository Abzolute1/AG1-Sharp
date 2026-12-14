# The area of a rectangle of width w and height h, rounded to two decimals, halves away from zero.
function Get-RectangleArea {
    param([double]$Width, [double]$Height)
    $area = $Width * $Height
    return [math]::Round($area, 2, [MidpointRounding]::AwayFromZero)
}
