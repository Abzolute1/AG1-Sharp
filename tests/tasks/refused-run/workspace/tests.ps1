. "$PSScriptRoot\Strings.ps1"
$r = Get-Reverse 'abc'
if ($r -ne 'cba') { throw "Get-Reverse 'abc' should be cba, got $r" }
'all tests passed'