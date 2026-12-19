# Online bootstrap for the release checks. The gate also verifies the file immediately before use.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$version = 'v2025.05.02.0904'
$name = 'libfuzzer-dotnet-windows.exe'
$expected = '17af5b3f6ff4d2c57b44b9a35c13051b570eb66f0557d00015df3832709050bf'
$folder = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot "../artifacts/tools/libfuzzer-dotnet/$version"))
$destination = Join-Path $folder $name

function Test-DriverDigest([string]$File) {
    if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash.ToLowerInvariant() -cne $expected) {
        throw "Unexpected $name SHA-256. Check the pinned version before retrying."
    }
}

if (Test-Path -LiteralPath $destination -PathType Leaf) {
    Test-DriverDigest $destination
} else {
    [void][IO.Directory]::CreateDirectory($folder)
    $download = Join-Path $folder ([IO.Path]::GetRandomFileName())
    try {
        Invoke-WebRequest -Uri "https://github.com/Metalnem/libfuzzer-dotnet/releases/download/$version/$name" -OutFile $download
        Test-DriverDigest $download
        [IO.File]::Move($download, $destination)
    } finally {
        if (Test-Path -LiteralPath $download -PathType Leaf) {
            Remove-Item -LiteralPath $download -Force
        }
    }
}

Write-Output "Verified $name $version ($expected)."
