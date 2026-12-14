param([string]$Configuration = "Release")

$ErrorActionPreference = "Stop"
Write-Host "Building Tally ($Configuration)"
dotnet build src/app -c $Configuration
if ($LASTEXITCODE -ne 0) { throw "build failed" }
Write-Host "Done."
