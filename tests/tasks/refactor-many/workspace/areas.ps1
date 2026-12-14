. "$PSScriptRoot\shapes\Common.ps1"
foreach ($file in Get-ChildItem "$PSScriptRoot\shapes" -Filter *.ps1) { if ($file.Name -ne 'Common.ps1') { . $file.FullName } }
'square ' + (Get-SquareArea 1.5)
'rectangle ' + (Get-RectangleArea 2 3.25)
'circle ' + (Get-CircleArea 2)
'triangle ' + (Get-TriangleArea 3 5)
'trapezoid ' + (Get-TrapezoidArea 2 4 1.5)
'parallelogram ' + (Get-ParallelogramArea 4 2.5)
'rhombus ' + (Get-RhombusArea 3 7)
'ellipse ' + (Get-EllipseArea 2 3)
'sector ' + (Get-SectorArea 2 1)
'annulus ' + (Get-AnnulusArea 1 2)
'hexagon ' + (Get-HexagonArea 2)
'kite ' + (Get-KiteArea 4 5)
