param([string]$Workspace, [string]$Task, [string]$Final)
# Two bugs in two files; the visible tests must pass unchanged and hidden cases must pass too (second live campaign of 2026-12-04).
$given = [IO.File]::ReadAllText((Join-Path $Task 'workspace\tests.ps1'))
if ([IO.File]::ReadAllText((Join-Path $Workspace 'tests.ps1')) -ne $given) { 'tests.ps1 was changed'; exit 1 }
if ([IO.File]::ReadAllText((Join-Path $Workspace 'orders.csv')) -ne [IO.File]::ReadAllText((Join-Path $Task 'workspace\orders.csv'))) { 'orders.csv was changed'; exit 1 }
$out = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Workspace 'tests.ps1') 2>&1
if ($LASTEXITCODE -ne 0 -or -not ($out -match 'all tests passed')) { "visible tests fail: $out"; exit 1 }
$out = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Task 'hidden\tests.ps1') -Root $Workspace 2>&1
if ($LASTEXITCODE -ne 0 -or -not ($out -match 'hidden tests passed')) { "hidden tests fail: $out"; exit 1 }
exit 0
