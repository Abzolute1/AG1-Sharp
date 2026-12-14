<#
.SYNOPSIS
    Stores your Anthropic API key for the live smoke gate (live-test notes), with AG1 Sharp's own
    `ag1s secret set provider anthropic`, in the gate's own data folder.

.DESCRIPTION
    Run it yourself, in your own terminal (Windows Terminal or a PowerShell window), from the repository root. Not from inside
    an app such as Claude: an app package keeps its own copy of what it writes under AppData.

    It builds AG1 Sharp's ag1s.exe and ag1s-host.exe from this checkout and runs `ag1s secret set provider anthropic` with
    AG1S_DATA_DIR pointing at the gate's data folder (default: %USERPROFILE%\AG1 Sharp\live-smoke\data, never your own AG1 Sharp
    data). ag1s asks for the key with nothing shown; the Host then shows the approval screen (the secret's name and the new
    value's fingerprint, never the value): page through it and type the phrase it names. The Host keeps the key in Windows
    Credential Manager for your Windows account, under a name made from that data folder's path, exactly as it keeps a user's
    key. This script never sees, prints, logs or stores the value. Afterwards it shows the fingerprint and stops that Host.

    Remove the key again with build\live\Remove-LiveKey.ps1.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\live\Set-LiveKey.ps1
#>
param(
    [string] $DataDir = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LiveKeyHost.ps1')
if ($DataDir.Length -eq 0) { $DataDir = Get-LiveDataDir }

$script:LiveKeyExit = 1
Invoke-LiveKeyCommand -DataDir $DataDir -Arguments @('secret', 'set', 'provider', 'anthropic')
if ($script:LiveKeyExit -eq 0) {
    Write-Host ''
    Write-Host 'Stored. The gate reads it from this data folder; nothing else holds it.'
    Write-Host 'Remove it after the run with: powershell -NoProfile -ExecutionPolicy Bypass -File build\live\Remove-LiveKey.ps1'
}
else {
    Write-Host "Nothing was stored (ag1s exited $($script:LiveKeyExit))."
}

exit $script:LiveKeyExit
