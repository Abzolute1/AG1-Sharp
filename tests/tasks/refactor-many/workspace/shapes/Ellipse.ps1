# The area of an ellipse with semi-axes a and b, rounded to two decimals, halves away from zero.
function Get-EllipseArea {
    param([double]$A, [double]$B)
    $area = [math]::PI * $A * $B
    return [math]::Round($area, 2, [MidpointRounding]::AwayFromZero)
}
