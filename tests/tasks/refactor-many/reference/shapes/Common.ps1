# Helpers shared by the shape files. areas.ps1 loads this file before the shapes.

# A shape's area rounded to two decimals, halves away from zero.
function Round-Area {
    param([double]$Value)
    return [math]::Round($Value, 2, [MidpointRounding]::AwayFromZero)
}
