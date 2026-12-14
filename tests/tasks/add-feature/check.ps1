param([string]$Workspace, [string]$Task, [string]$Final)
$ok = & powershell -NoProfile -ExecutionPolicy Bypass -Command ". '$Workspace\Text.ps1'; if ((Get-WordCount 'a b  c') -eq 3 -and (Get-WordCount '') -eq 0 -and (Get-WordCount '   ') -eq 0 -and (Get-WordCount ('one' + [char]9 + 'two' + [char]10 + 'three')) -eq 3 -and (ConvertTo-Title 'ab cd') -eq 'Ab Cd') { 'ok' }" 2>&1
if (-not ($ok -match '^ok$')) { "Get-WordCount wrong: $ok"; exit 1 }
if (-not (Select-String -Path (Join-Path $Workspace 'tests.ps1') -Pattern 'Get-WordCount' -Quiet)) { 'tests.ps1 does not test Get-WordCount'; exit 1 }
$out = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Workspace 'tests.ps1') 2>&1
if ($LASTEXITCODE -ne 0) { "tests fail: $out"; exit 1 }
exit 0