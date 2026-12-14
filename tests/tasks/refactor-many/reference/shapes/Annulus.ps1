# The area of a ring between radius r and a larger radius R, rounded to two decimals, halves away from zero.
function Get-AnnulusArea {
    param([double]$Inner, [double]$Outer)
    $area = [math]::PI * ($Outer * $Outer - $Inner * $Inner)
    return Round-Area $area
}
