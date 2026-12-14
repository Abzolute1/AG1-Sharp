Import-Module "$PSScriptRoot\Helpers.psm1" -Force
if ((Get-Initials 'Ada Lovelace') -ne 'AL') { throw 'Get-Initials' }
'all tests passed'
