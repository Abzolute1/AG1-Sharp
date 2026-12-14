<#
.SYNOPSIS
    Deletes the Anthropic API key Set-LiveKey.ps1 stored for the live smoke gate (live-test notes), with AG1 Sharp's
    own `ag1s secret delete provider anthropic`.

.DESCRIPTION
    Run it yourself, in your own terminal, from the repository root. With AG1S_DATA_DIR pointing at the gate's data folder it runs
    `ag1s secret delete provider anthropic`, whose approval screen shows the stored value's fingerprint: type the phrase it names.
    Then it lists the Windows Credential Manager entries still kept for that folder. One may remain, `install/fingerprint-key`: the
    random key the Host computes fingerprints with, which holds nothing of yours. With -All it deletes that one too (cmdkey).

    The data folder itself (journal, run transcripts) is yours to keep or delete; this script deletes no file.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\live\Remove-LiveKey.ps1
#>
param(
    [string] $DataDir = '',
    [switch] $All
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LiveKeyHost.ps1')
if ($DataDir.Length -eq 0) { $DataDir = Get-LiveDataDir }

$script:LiveKeyExit = 1
Invoke-LiveKeyCommand -DataDir $DataDir -Arguments @('secret', 'delete', 'provider', 'anthropic')

$prefix = Get-LiveCredentialPrefix -DataDir $DataDir
$left = @(cmdkey /list | Select-String -SimpleMatch "$prefix/" | ForEach-Object { ($_.Line -split 'target=', 2)[-1].Trim() })
if ($left.Count -eq 0) {
    Write-Host "No credential of the gate's data folder is left ($prefix/...)."
}
else {
    Write-Host "Credentials still kept for the gate's data folder:"
    $left | ForEach-Object { Write-Host "  $_" }
    if ($All) {
        foreach ($target in $left) { cmdkey "/delete:$target" | Out-Null }
        Write-Host 'Deleted.'
    }
    elseif ($left | Where-Object { $_ -like '*/provider/anthropic' }) {
        Write-Host 'The Anthropic key is still there: run this script again, or add -All to delete every entry above.'
    }
}

exit $script:LiveKeyExit
