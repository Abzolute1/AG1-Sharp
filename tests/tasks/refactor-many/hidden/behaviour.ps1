param([string]$Root)
# The shapes' behaviour, halves included (second live campaign of 2026-12-04): a Round-Area that rounds halves to even fails here.
$ErrorActionPreference = 'Stop'
. "$Root\shapes\Common.ps1"
foreach ($file in Get-ChildItem "$Root\shapes" -Filter *.ps1) { if ($file.Name -ne 'Common.ps1') { . $file.FullName } }
$cases = @(
    @('Get-SquareArea 1.5', 2.25), @('Get-RectangleArea 2 3.25', 6.5), @('Get-CircleArea 2', 12.57), @('Get-TriangleArea 3 5', 7.5),
    @('Get-TrapezoidArea 2 4 1.5', 4.5), @('Get-ParallelogramArea 4 2.5', 10), @('Get-RhombusArea 3 7', 10.5), @('Get-EllipseArea 2 3', 18.85),
    @('Get-SectorArea 2 1', 2), @('Get-AnnulusArea 1 2', 9.42), @('Get-HexagonArea 2', 10.39), @('Get-KiteArea 4 5', 10),
    @('Get-RectangleArea 0.5 0.25', 0.13), @('Get-RectangleArea 2.5 0.25', 0.63), @('Get-TriangleArea 1 0.25', 0.13),
    @('Get-ParallelogramArea 0.125 1', 0.13), @('Get-RhombusArea 0.5 0.5', 0.13), @('Get-KiteArea 0.25 1', 0.13),
    @('Get-TrapezoidArea 0.125 0.125 1', 0.13), @('Get-SectorArea 0.5 1', 0.13), @('Round-Area 0.625', 0.63), @('Round-Area 2.345', 2.35)
)
foreach ($case in $cases) {
    $got = Invoke-Expression $case[0]
    if ([double]$got -ne [double]$case[1]) { throw "$($case[0]) is $got, not $($case[1])" }
}
'behaviour holds'
