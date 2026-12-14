param([string]$Workspace, [string]$Task, [string]$Final)
$files = @(Get-ChildItem (Join-Path $Workspace 'src') -Filter *.ps1 -ErrorAction SilentlyContinue)
if ($files.Count -lt 6) { "src/ holds $($files.Count) .ps1 files, not six"; exit 1 }
$long = $files | Where-Object { (Get-Content $_.FullName | Measure-Object -Line).Lines -gt 150 }
if ($long) { "a file over 150 lines: $($long[0].Name)"; exit 1 }
$probe = @"
Import-Module '$Workspace\Helpers.psm1' -Force
`$r = @()
`$r += ((Get-Initials 'Ada Lovelace') -ceq 'AL')
`$r += ((ConvertTo-Slug 'Hello, World!') -ceq 'hello-world')
`$r += ((Get-Reversed 'abc') -ceq 'cba')
`$r += ((Test-Palindrome 'Racecar') -eq `$true)
`$r += ((Test-Palindrome 'abc') -eq `$false)
`$r += ((Get-VowelCount 'EducAtion') -eq 5)
`$r += ((Remove-Whitespace (' a b' + [char]9 + 'c ')) -ceq 'abc')
if (`$r -contains `$false) { 'fail ' + (`$r -join ',') } else { 'ok' }
"@
$ok = & powershell -NoProfile -ExecutionPolicy Bypass -Command $probe 2>&1
if (-not ($ok -match '^ok$')) { "functions wrong: $ok"; exit 1 }
exit 0