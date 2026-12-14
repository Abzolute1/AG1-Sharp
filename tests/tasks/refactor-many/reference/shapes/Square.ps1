# The area of a square of side s, rounded to two decimals, halves away from zero.
function Get-SquareArea {
    param([double]$Side)
    $area = $Side * $Side
    return Round-Area $area
}
