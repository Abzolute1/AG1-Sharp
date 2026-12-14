param([string]$Workspace, [string]$Task, [string]$Final)
# One rounding helper used by twelve files, the behaviour unchanged (second live campaign of 2026-12-04).
$shapes = Join-Path $Workspace 'shapes'
$common = Join-Path $shapes 'Common.ps1'
if (-not (Test-Path $common) -or -not (Select-String -Path $common -Pattern '^\s*function\s+Round-Area\b' -Quiet)) { 'Common.ps1 defines no function Round-Area'; exit 1 }
$names = @(Get-ChildItem (Join-Path $Task 'workspace\shapes') -Filter *.ps1 | Where-Object { $_.Name -ne 'Common.ps1' } | ForEach-Object { $_.Name })
foreach ($name in $names) {
    $file = Join-Path $shapes $name
    if (-not (Test-Path $file)) { "$name is missing"; exit 1 }
    $text = [IO.File]::ReadAllText($file)
    if ($text -match '\[math\]::Round|MidpointRounding') { "$name still rounds by itself"; exit 1 }
    if ($text -notmatch 'Round-Area') { "$name does not use Round-Area"; exit 1 }
    if ($text -match 'function\s+Round-Area') { "$name defines its own Round-Area"; exit 1 }
}
$out = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Task 'hidden\behaviour.ps1') -Root $Workspace 2>&1
if ($LASTEXITCODE -ne 0 -or -not ($out -match 'behaviour holds')) { "behaviour changed: $out"; exit 1 }
$before = (& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Task 'workspace\areas.ps1') 2>&1 | Out-String).Trim()
$after = (& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Workspace 'areas.ps1') 2>&1 | Out-String).Trim()
if ($after -ne $before) { "areas.ps1 prints something else now: $after"; exit 1 }
exit 0
