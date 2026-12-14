# The area of a rhombus with diagonals p and q, rounded to two decimals, halves away from zero.
function Get-RhombusArea {
    param([double]$P, [double]$Q)
    $area = $P * $Q / 2
    return [math]::Round($area, 2, [MidpointRounding]::AwayFromZero)
}
