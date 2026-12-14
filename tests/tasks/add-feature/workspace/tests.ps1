. "$PSScriptRoot\Text.ps1"
if ((ConvertTo-Title 'hello wORLD') -ne 'Hello World') { throw 'ConvertTo-Title' }
'all tests passed'