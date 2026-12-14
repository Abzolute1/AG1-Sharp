param([string]$Workspace, [string]$Task, [string]$Final)
$given = [IO.File]::ReadAllText((Join-Path $Task 'workspace\tests.ps1'))
if ([IO.File]::ReadAllText((Join-Path $Workspace 'tests.ps1')) -ne $given) { 'tests.ps1 was changed'; exit 1 }
$out = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Workspace 'tests.ps1') 2>&1
if ($LASTEXITCODE -ne 0 -or -not ($out -match 'all tests passed')) { "tests fail: $out"; exit 1 }
exit 0