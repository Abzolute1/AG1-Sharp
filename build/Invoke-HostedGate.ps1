#Requires -Version 7.2
# A hosted Windows runner starts as an administrator. Run the entire gate as a
# basic user, including the real install/uninstall check. Never prompt for a
# password, change machine policy or create an account on a contributor's PC.
[CmdletBinding()]
param(
    [switch]$Release,
    [ValidateSet('P8', 'P5', 'Arm64')]
    [string]$Phase = 'P8',
    [guid]$RunId = [guid]::Empty
)

$ErrorActionPreference = 'Stop'
if (!$IsWindows -or $env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Use dotnet run --project build/Ag1.Gate -c Release -- run P8 in a standard Windows terminal.'
}

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $root
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$administrator = [Security.Principal.WindowsPrincipal]::new($identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
$child = $RunId -ne [guid]::Empty
if (!$child) { $RunId = [guid]::NewGuid() }
$folder = Join-Path $root "artifacts/hosted/$RunId"
$log = Join-Path $folder 'progress.txt'
$done = Join-Path $folder 'exit.txt'

function Invoke-Arm64Checks {
    $project = 'tests/Ag1.Probe.Tests/Ag1.Probe.Tests.csproj'
    $native = dotnet msbuild $project -nologo -getProperty:Ag1TestRuntime
    if ($LASTEXITCODE -or $native -ne 'win-arm64') { throw 'Native ARM64 test helpers are required.' }
    foreach ($name in 'Cli', 'Host', 'ToolHost', 'Probe', 'JournalTool') {
        dotnet publish "src/Ag1.$name/Ag1.$name.csproj" -c Release -r win-arm64 -warnaserror --no-restore
        if ($LASTEXITCODE) { throw "ARM64 publish failed for $name." }
    }
    dotnet test --project $project -c Release --no-restore -- --filter-namespace Ag1.Probe.Tests.Probe
    if ($LASTEXITCODE) { throw 'ARM64 probe matrix failed.' }
}

function Invoke-StandardGate {
    if ($administrator) { throw 'The gate must run without administrator privileges.' }
    # Restore with the same identity that will replace project.assets.json in the offline gate.
    'Preparing the locked packages as a standard user.'
    dotnet restore Ag1.slnx --locked-mode -v quiet
    if ($LASTEXITCODE) { throw 'Solution restore failed.' }
    if ($Phase -eq 'Arm64') {
        Invoke-Arm64Checks
        return
    }
    dotnet restore tests/Ag1.AnalyzerCanary/Ag1.AnalyzerCanary.csproj --locked-mode -v quiet
    if ($LASTEXITCODE) { throw 'Analyzer canary restore failed.' }
    dotnet tool restore
    if ($LASTEXITCODE) { throw 'Tool restore failed.' }

    $arguments = @('run', '--project', 'build/Ag1.Gate', '-c', 'Release', '--no-restore', '--', 'run', $Phase)
    if ($Release) { $arguments += '--release' }
    if ($env:GITHUB_REF_TYPE -eq 'branch') { $arguments += '--keep-going' }
    "Running $Phase without administrator privileges."
    dotnet @arguments
    if ($LASTEXITCODE) { throw "$Phase exited $LASTEXITCODE." }
}

if ($child) {
    $code = 1
    try {
        Set-Content -LiteralPath $log -Value "Started gate process $PID."
        Invoke-StandardGate 2>&1 | ForEach-Object { Add-Content -LiteralPath $log -Value "$_" }
        $code = 0
    } catch {
        Add-Content -LiteralPath $log -Value $_.Exception.Message
    } finally {
        [IO.File]::WriteAllText("$done.tmp", "$code")
        [IO.File]::Move("$done.tmp", $done)
    }
    exit $code
}

if (!$administrator) {
    Invoke-StandardGate
    return
}

# Only a checkout path made of simple path components is passed to runas.
if ($PSCommandPath -notmatch '^[a-z]:\\[a-z0-9_.\\-]+$') { throw 'Unexpected runner checkout path.' }
New-Item -ItemType Directory -Path $folder | Out-Null
$command = "pwsh.exe -NoProfile -NonInteractive -WindowStyle Hidden -File $PSCommandPath -RunId $RunId -Phase $Phase"
if ($Release) { $command += ' -Release' }
$launcher = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32/runas.exe') -WindowStyle Hidden -PassThru -ArgumentList @('/trustlevel:0x20000', ('"' + $command + '"'))
if (!$launcher.WaitForExit(60000) -or $launcher.ExitCode -ne 0) {
    throw 'Could not start the checks with a standard user token.'
}

$elapsed = [Diagnostics.Stopwatch]::StartNew()
$printed = 0
while ($true) {
    $complete = Test-Path -LiteralPath $done
    if (Test-Path -LiteralPath $log) {
        $lines = @(Get-Content -LiteralPath $log)
        while ($printed -lt $lines.Count) { $lines[$printed++] }
    } elseif ($elapsed.Elapsed.TotalMinutes -gt 1) {
        throw 'The standard user process never started.'
    }
    if ($complete) { break }
    if ($elapsed.Elapsed.TotalMinutes -gt 315) { throw 'The standard user checks timed out.' }
    Start-Sleep -Seconds 2
}
if ([IO.File]::ReadAllText($done) -ne '0') { throw 'The standard user gate failed.' }
