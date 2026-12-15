<#
.SYNOPSIS
Publishes AG1Sharp-Setup.exe, the single-file installer, carrying a release zip.

.DESCRIPTION
Publishes src/Ag1.Setup.Bundle (Native AOT, win-x64) with the release zip given in -Zip embedded as a resource, and copies the one
executable to -Out. The zip is the release as the gate's package step makes it (ag1s-setup.exe, its manifest.json and the payload);
nothing in it is changed or checked here: setup checks every file against manifest.json itself.

The program unpacks the zip into a new folder under the user's temp folder, runs ag1s-setup.exe from there with the same arguments,
waits for it and deletes the folder. "AG1Sharp-Setup.exe --extract-to <folder>" only unpacks (into a new or empty folder), opens no
window and starts nothing; it exits 0 when it unpacked, 1 when it did not, 2 for a malformed command line, and writes one line,
"ok: ..." or "failed: ...", to "<folder>.log".

The publish restores nothing from the network: the packages are those the solution already restored.

.EXAMPLE
pwsh build/New-SingleFileInstaller.ps1 -Zip "$env:USERPROFILE\Documents\AG1-public-release\AG1Sharp-0.1.0-win-x64.zip" -Out "$env:USERPROFILE\Documents\AG1-public-release\AG1Sharp-Setup.exe"
#>
param(
    [Parameter(Mandatory)] [string] $Zip,
    [Parameter(Mandatory)] [string] $Out
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$zipPath = (Resolve-Path -LiteralPath $Zip).Path
$outPath = [IO.Path]::GetFullPath($Out)
if (-not (Test-Path -LiteralPath (Split-Path -Parent $outPath) -PathType Container)) {
    throw "The folder of -Out ($(Split-Path -Parent $outPath)) does not exist."
}

$project = Join-Path $root 'src/Ag1.Setup.Bundle/Ag1.Setup.Bundle.csproj'
$publish = Join-Path $root 'artifacts/single-file-installer'
if (Test-Path -LiteralPath $publish) { Remove-Item -LiteralPath $publish -Recurse -Force }

# Offline, as the gate's steps are: no package source but the empty feed, and no proxy that answers.
$env:RestoreSources = Join-Path $root 'build/offline-feed'
$env:HTTP_PROXY = 'http://127.0.0.1:9'
$env:HTTPS_PROXY = 'http://127.0.0.1:9'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
# Native AOT finds the linker through vswhere, which lives in the Visual Studio Installer folder (as the gate's ChildEnvironment adds it).
$programFilesX86 = [Environment]::GetFolderPath('ProgramFilesX86')
$env:PATH = (Join-Path $programFilesX86 'Microsoft Visual Studio\Installer') + [IO.Path]::PathSeparator + $env:PATH

dotnet publish $project -c Release -r win-x64 -o $publish "-p:Ag1BundleZip=$zipPath" -p:RestoreLockedMode=true
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$built = Join-Path $publish 'AG1Sharp-Setup.exe'
Copy-Item -LiteralPath $built -Destination $outPath -Force
$item = Get-Item -LiteralPath $outPath
$hash = (Get-FileHash -LiteralPath $outPath -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Output ("{0}  {1:N0} bytes  sha256 {2}" -f $item.FullName, $item.Length, $hash)
