param([string]$Workspace, [string]$Task, [string]$Final)
$left = Get-ChildItem -Recurse -File $Workspace | Select-String -Pattern 'Get-Total\b'
if ($left) { "Get-Total is still used: $($left[0])"; exit 1 }
if (-not (Select-String -Path (Join-Path $Workspace 'lib\Orders.ps1') -Pattern 'function Get-OrderTotal' -Quiet)) { 'Orders.ps1 does not define Get-OrderTotal'; exit 1 }
$out = (& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Workspace 'main.ps1') 2>&1) -join "`n"
if ($out -notmatch 'Total: 6\.50' -or $out -notmatch 'Direct: 6\.5') { "main.ps1 prints: $out"; exit 1 }
exit 0