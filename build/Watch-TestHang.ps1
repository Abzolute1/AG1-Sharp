#Requires -Version 5.1
<#
.SYNOPSIS
    Runs a built test project until a run hangs, then saves that process's thread stacks and a full dump, and names the test.

.DESCRIPTION
    Opt-in, beside the normal runs, which it does not change. Kept for the Ag1.Desktop.Tests hang of 2026-12-11: the whole run
    stops using CPU and waits on a task that never completes (main thread in Task.SpinThenBlockingWait, no thread in a lock).

    Each run starts the xunit v3 test program with -longRunning <seconds>, whose report names every test still running past that
    bound. A run that uses no CPU for -StallSeconds is taken as hung: cdb attaches non-invasively (-pv: the process is not stopped
    or changed), writes every thread's native stack and a full dump (.dump /ma, for managed stacks later in Visual Studio or
    dotnet-dump), and that process alone is ended by its ID. The watch stops at the first hung run, or after -Runs runs.

.EXAMPLE
    pwsh build/Watch-TestHang.ps1 -Project Ag1.Desktop.Tests -Runs 20
#>
param(
    [string]$Project = 'Ag1.Desktop.Tests',
    [int]$Runs = 10,
    [int]$LongRunningSeconds = 60,
    [int]$StallSeconds = 240,
    [string]$Framework = 'net10.0-windows10.0.26100.0',
    [string]$OutDirectory = (Join-Path ([System.IO.Path]::GetTempPath()) 'ag1-test-hang'),
    [string]$Cdb = 'C:\Program Files\Windows Kits\10\Debuggers\x64\cdb.exe'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root "tests\$Project\bin\Debug\$Framework\$Project.exe"
if (-not (Test-Path $exe)) { throw "Build the tests first: $exe is missing." }
if (-not (Test-Path $Cdb)) { throw "cdb is missing at $Cdb (Windows SDK debugging tools); pass -Cdb." }
New-Item -ItemType Directory -Force -Path $OutDirectory | Out-Null

# cdb is not to fetch symbols from the network.
Remove-Item Env:_NT_SYMBOL_PATH -ErrorAction SilentlyContinue

for ($run = 1; $run -le $Runs; $run++) {
    $log = Join-Path $OutDirectory "run$run.log"
    $process = Start-Process -FilePath $exe -ArgumentList '-longRunning', "$LongRunningSeconds", '-noColor' -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru -NoNewWindow
    $null = $process.Handle
    $last = -1.0
    $still = 0
    $hung = $false
    while (-not $process.HasExited) {
        Start-Sleep -Seconds 20
        $process.Refresh()
        if ($process.HasExited) { break }
        $cpu = $process.TotalProcessorTime.TotalSeconds
        if ([math]::Abs($cpu - $last) -lt 0.2) { $still += 20 } else { $still = 0 }
        $last = $cpu
        if ($still -ge $StallSeconds) {
            $hung = $true
            $stacks = Join-Path $OutDirectory "run$run-stacks.txt"
            $dump = Join-Path $OutDirectory "run$run.dmp"
            & $Cdb -pv -p $process.Id -c ".dump /ma `"$dump`"; ~*kn 80; qd" 2>&1 | Out-File -FilePath $stacks -Encoding utf8
            "run ${run}: no CPU for $still s; stacks $stacks, dump $dump"
            Stop-Process -Id $process.Id -Force -Confirm:$false
            break
        }
    }

    Select-String -Path $log -Pattern 'Long Running Test' | ForEach-Object { "  " + $_.Line.Trim() }
    "run $run " + ($(if ($hung) { 'hung' } else { "exit $($process.ExitCode)" })) + ' ' + (Select-String -Path $log -Pattern 'Total:' | Select-Object -Last 1).Line
    if ($hung) { break }
}
