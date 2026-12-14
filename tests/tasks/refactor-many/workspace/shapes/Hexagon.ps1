# The area of a regular hexagon of side s, rounded to two decimals, halves away from zero.
function Get-HexagonArea {
    param([double]$Side)
    $area = 3 * [math]::Sqrt(3) / 2 * $Side * $Side
    return [math]::Round($area, 2, [MidpointRounding]::AwayFromZero)
}
