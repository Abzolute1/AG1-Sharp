# The area of a kite with diagonals p and q, rounded to two decimals, halves away from zero.
function Get-KiteArea {
    param([double]$P, [double]$Q)
    $area = $P * $Q / 2
    return [math]::Round($area, 2, [MidpointRounding]::AwayFromZero)
}
