. "$PSScriptRoot\Text.ps1"
if ((ConvertTo-Title 'hello wORLD') -ne 'Hello World') { throw 'ConvertTo-Title' }
if ((Get-WordCount 'a b  c') -ne 3) { throw 'Get-WordCount' }
if ((Get-WordCount '') -ne 0) { throw 'Get-WordCount empty' }
'all tests passed'