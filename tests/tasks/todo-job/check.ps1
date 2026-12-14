param([string]$Workspace, [string]$Task, [string]$Final)
foreach ($d in 'src', 'tests', 'docs') {
    $f = Join-Path $Workspace "$d\README.md"
    if (-not (Test-Path $f)) { "missing $d/README.md"; exit 1 }
    if ((Get-Content $f -TotalCount 1).Trim() -ne "# $d") { "$d/README.md starts wrong"; exit 1 }
}
$ignore = @(Get-Content (Join-Path $Workspace '.gitignore') -ErrorAction SilentlyContinue | ForEach-Object { $_.Trim() })
if (-not ($ignore -contains 'bin/' -and $ignore -contains 'obj/')) { '.gitignore lacks bin/ or obj/'; exit 1 }
if ((Get-Content (Join-Path $Workspace 'VERSION') -ErrorAction SilentlyContinue | Select-Object -First 1) -ne '0.1.0') { 'VERSION wrong'; exit 1 }
exit 0