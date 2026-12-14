<#
.SYNOPSIS
    Rebuilds AG1 Sharp from this working tree and installs it on this PC the way a user would, then checks the installation.

.DESCRIPTION
    1. Builds and publishes what a release ships, through the gate's own steps (`Ag1.Gate package`): the desktop in Release and
       the Native AOT executables, assembled with the manifest `ag1s setup install` verifies, in artifacts\install\payload. Each
       run replaces that folder. A failed build stops here, and the installed copy is left alone.
    2. Hands the rest to a second run of this script that Explorer starts, outside any app package, so that the PATH, the
       registry, the Start menu and the data folders it sees are the person's own (a script run from inside a packaged app, such
       as the Claude app, would otherwise see the package's private copy of AppData). That run:
       - closes a running installed copy politely: only processes whose image lies in the installation folder, never by name;
         it waits (up to -TurnWaitMinutes) for a session's running turn or open question, asks the desktop window to close,
         asks the Host to stop through `ag1s host stop`, and only stops by process id what has not exited 30 s later, saying so;
       - runs `ag1s setup install` from the payload;
       - checks every installed file's SHA-256 against the manifest, the Start-menu shortcut, the Windows apps list entry, the
         PATH entry, and that the installed `ag1s --version` names the commit just built;
       - with -CheckWindow, opens the installed desktop from its Start-menu shortcut, checks its window has an icon, and closes it.
    3. Prints one PASS or FAIL line with the commit, and writes a log to %USERPROFILE%\AG1 Sharp\install-logs (the last 10 kept).

    It never reads or writes the person's data: no sessions, journal, keys or settings. It needs no answer from anyone.
    Exit 0 on PASS, 1 on FAIL.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\Install-Local.ps1

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\Install-Local.ps1 -CheckWindow
#>
[CmdletBinding()]
param(
    # How long to wait for a running turn or an open question before closing the installed copy anyway.
    [int]$TurnWaitMinutes = 10,
    # Also open the installed desktop, check its window's icon, and close it again.
    [switch]$CheckWindow,
    # The part Explorer runs; not for people. It writes its result to -Result and its log to -StepLog.
    [switch]$OwnerStep,
    [string]$Commit = '',
    [string]$Result = '',
    [string]$StepLog = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$Repo = Split-Path -Parent $PSScriptRoot
$Work = Join-Path $Repo 'artifacts\install'
$Payload = Join-Path $Work 'payload'
$Install = Join-Path $env:LOCALAPPDATA 'Programs\AG1Sharp'
$Shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\AG1 Sharp.lnk'
$UninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AG1Sharp'
$Desktop = Join-Path $Install 'ag1s-desktop.exe'
$Client = Join-Path $Install 'ag1s.exe'

function ConvertTo-Argument([string]$Text) {
    if ($Text.Length -gt 0 -and $Text -notmatch '[\s"]') { return $Text }
    return '"' + ($Text -replace '"', '\"') + '"'
}

# Runs a program to its end (or its time limit), with its output captured. Its console is this script's. With -Attached its input
# and output stay that console, uncaptured: ag1s asks to be the owner only when it talks to a person's console.
function Invoke-Native([string]$FilePath, [string[]]$Arguments, [int]$TimeoutSeconds = 300, [string]$WorkingDirectory = $Repo, [switch]$Attached) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $FilePath
    $info.Arguments = (@($Arguments) | ForEach-Object { ConvertTo-Argument $_ }) -join ' '
    $info.WorkingDirectory = $WorkingDirectory
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = -not $Attached
    $info.RedirectStandardError = -not $Attached
    $info.CreateNoWindow = $false
    $process = [System.Diagnostics.Process]::Start($info)
    if ($Attached) {
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            & taskkill.exe /T /F /PID $process.Id | Out-Null
            throw "$([IO.Path]::GetFileName($FilePath)) $($info.Arguments) did not finish within $TimeoutSeconds s and was stopped."
        }
        return [pscustomobject]@{ ExitCode = $process.ExitCode; Output = '(shown in its own console)' }
    }

    $out = $process.StandardOutput.ReadToEndAsync()
    $err = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        # Only the process this script started, and what it started, by id.
        & taskkill.exe /T /F /PID $process.Id | Out-Null
        throw "$([IO.Path]::GetFileName($FilePath)) $($info.Arguments) did not finish within $TimeoutSeconds s and was stopped."
    }

    $process.WaitForExit()
    $text = ''
    if ($out.Wait(30000)) { $text += $out.Result }
    if ($err.Wait(30000)) { $text += $err.Result }
    [pscustomobject]@{ ExitCode = $process.ExitCode; Output = $text.TrimEnd() }
}

# ---------------------------------------------------------------------------------------------------------------------------------
# The part Explorer runs, as the person, outside any package.
# ---------------------------------------------------------------------------------------------------------------------------------

$Problems = New-Object System.Collections.Generic.List[string]
$Notes = New-Object System.Collections.Generic.List[string]

function Say([string]$Text) {
    $line = '{0:HH:mm:ss}  {1}' -f (Get-Date), $Text
    Add-Content -LiteralPath $StepLog -Value $line -Encoding UTF8
}

function Get-InstalledProcesses {
    $prefix = $Install.TrimEnd('\') + '\'
    @(Get-Process | Where-Object {
            $path = $null
            try { $path = $_.Path } catch { $path = $null }
            $null -ne $path -and $path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)
        })
}

function Wait-Gone([int[]]$Ids, [int]$Seconds) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        $alive = @($Ids | Where-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue })
        if ($alive.Count -eq 0) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return $false
}

function Describe($Processes) { (@($Processes) | ForEach-Object { '{0} ({1})' -f $_.ProcessName, $_.Id }) -join ', ' }

# Waits while a session has a turn running or a question open, up to -TurnWaitMinutes.
function Wait-ForTurns {
    $deadline = (Get-Date).AddMinutes($TurnWaitMinutes)
    $said = $false
    while ($true) {
        if (@(Get-InstalledProcesses | Where-Object { $_.ProcessName -eq 'ag1s-host' }).Count -eq 0) { return }
        $listed = Invoke-Native $Client @('session', 'list') -TimeoutSeconds 60
        if ($listed.ExitCode -ne 0) {
            Say "Could not list the sessions (ag1s exited $($listed.ExitCode)); not waiting for turns."
            return
        }

        $busy = @($listed.Output -split "`r?`n" | Where-Object { $_ -match 'a turn is running|a question waits for an answer' })
        if ($busy.Count -eq 0) {
            Say 'No session has a turn running or a question waiting.'
            return
        }

        if ((Get-Date) -ge $deadline) {
            $Notes.Add("$($busy.Count) session(s) still had a turn running or a question open after $TurnWaitMinutes min and were stopped")
            Say "Still busy after $TurnWaitMinutes min; closing anyway: $($busy -join ' | ')"
            return
        }

        if (-not $said) { Say "Waiting up to $TurnWaitMinutes min for $($busy.Count) busy session(s): $($busy -join ' | ')"; $said = $true }
        Start-Sleep -Seconds 15
    }
}

# Closes the installed copy: the desktop's window first, then the Host through its own shutdown, then, by id, what is left.
function Stop-InstalledCopy([bool]$WaitForTurns) {
    $running = @(Get-InstalledProcesses)
    if ($running.Count -eq 0) { Say 'No installed copy is running.'; return }
    Say "Running from the installation: $(Describe $running)"
    if ($WaitForTurns) { Wait-ForTurns }

    $desktops = @(Get-InstalledProcesses | Where-Object { $_.ProcessName -eq 'ag1s-desktop' })
    foreach ($window in $desktops) {
        if ($window.CloseMainWindow()) { Say "Asked the desktop window ($($window.Id)) to close." }
    }
    if ($desktops.Count -gt 0 -and -not (Wait-Gone @($desktops | ForEach-Object { $_.Id }) 30)) { Say 'The desktop did not close within 30 s.' }

    if (@(Get-InstalledProcesses | Where-Object { $_.ProcessName -eq 'ag1s-host' }).Count -gt 0) {
        # host.stop is the owner's: ag1s runs on this window's console, as a person's terminal would run it.
        $stopped = Invoke-Native $Client @('host', 'stop') -TimeoutSeconds 60 -Attached
        Say "ag1s host stop exited $($stopped.ExitCode)."
    }

    $left = @(Get-InstalledProcesses)
    if ($left.Count -gt 0 -and -not (Wait-Gone @($left | ForEach-Object { $_.Id }) 30)) {
        foreach ($process in @(Get-InstalledProcesses)) {
            Say "Stopping $(Describe $process): it had not exited 30 s after being asked to."
            $Notes.Add("stopped $($process.ProcessName) ($($process.Id)), which did not exit when asked")
            Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        }
        $remaining = @(Get-InstalledProcesses)
        if ($remaining.Count -gt 0 -and -not (Wait-Gone @($remaining | ForEach-Object { $_.Id }) 15)) {
            throw "Could not close the installed copy: $(Describe (Get-InstalledProcesses)) still running."
        }
    }

    Say 'The installed copy is closed.'
}

function Test-Installation {
    $manifestPath = Join-Path $Payload 'manifest.json'
    $entries = @((Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json).PSObject.Properties)
    $bad = New-Object System.Collections.Generic.List[string]
    foreach ($entry in $entries) {
        $file = Join-Path $Install ($entry.Name -replace '/', '\')
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { $bad.Add("$($entry.Name) is missing"); continue }
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() -ne [string]$entry.Value) { $bad.Add("$($entry.Name) differs") }
    }
    $installedManifest = Join-Path $Install 'manifest.json'
    if (-not (Test-Path -LiteralPath $installedManifest) -or (Get-FileHash -LiteralPath $installedManifest).Hash -ne (Get-FileHash -LiteralPath $manifestPath).Hash) { $bad.Add('manifest.json differs') }
    $count = @(Get-ChildItem -LiteralPath $Install -Recurse -File).Count
    if ($count -ne $entries.Count + 1) { $bad.Add("the installation holds $count files, the manifest names $($entries.Count + 1)") }
    if (@($entries | Where-Object { $_.Name -eq 'Assets/AppIcon.ico' }).Count -ne 1) { $bad.Add('the manifest does not name Assets/AppIcon.ico') }
    if ($bad.Count -gt 0) { $Problems.Add("installed files: $(@($bad | Select-Object -First 5) -join '; ')") }
    Say "Checked $($entries.Count) installed files against the manifest: $($bad.Count) problem(s)."

    if (-not (Test-Path -LiteralPath $Shortcut)) {
        $Problems.Add("the Start-menu shortcut $Shortcut is missing")
    }
    else {
        $link = (New-Object -ComObject WScript.Shell).CreateShortcut($Shortcut)
        Say "Shortcut: $($link.TargetPath), icon $($link.IconLocation)"
        if ($link.TargetPath -ne $Desktop) { $Problems.Add("the Start-menu shortcut points at $($link.TargetPath), not $Desktop") }
        if (-not $link.IconLocation.StartsWith($Desktop, [StringComparison]::OrdinalIgnoreCase)) { $Problems.Add("the Start-menu shortcut's icon is $($link.IconLocation)") }
    }

    $entry = Get-ItemProperty -LiteralPath $UninstallKey -ErrorAction SilentlyContinue
    if ($null -eq $entry) { $Problems.Add('the Windows apps list entry is missing') }
    else {
        Say "Apps list entry: $($entry.DisplayName) $($entry.DisplayVersion), icon $($entry.DisplayIcon)"
        if ($entry.DisplayIcon -ne $Desktop) { $Problems.Add("the apps list icon is $($entry.DisplayIcon), not $Desktop") }
    }

    $userPath = ''
    $environment = Get-ItemProperty -LiteralPath 'HKCU:\Environment' -ErrorAction SilentlyContinue
    if ($null -ne $environment -and $null -ne $environment.PSObject.Properties['Path']) { $userPath = [string]$environment.Path }
    $onPath = @($userPath -split ';' | Where-Object { [Environment]::ExpandEnvironmentVariables($_.Trim()).TrimEnd('\') -ieq $Install.TrimEnd('\') }).Count -gt 0
    if (-not $onPath) { $Problems.Add('the installation is not on the PATH') }

    $version = Invoke-Native $Client @('--version') -TimeoutSeconds 30
    Say "Installed: $($version.Output)"
    $short = $Commit.Substring(0, 7)
    if ($version.ExitCode -ne 0 -or $version.Output -notmatch "commit $short\b") { $Problems.Add("the installed ag1s --version says '$($version.Output)', not commit $short") }
    $product = (Get-Item -LiteralPath $Desktop).VersionInfo.ProductVersion
    if ($product -notmatch "\+$Commit") { $Problems.Add("the installed desktop is version $product, not commit $short") }
}

function Test-Window {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace Ag1Install {
    public static class WindowIcon {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
        // WM_GETICON: 0 the small icon, 1 the large one, 2 the small one Windows made. -1 when the window did not answer.
        public static long Of(IntPtr window, int kind) {
            IntPtr result;
            return SendMessageTimeout(window, 0x007F, (IntPtr)kind, IntPtr.Zero, 0x0002, 5000, out result) == IntPtr.Zero ? -1 : result.ToInt64();
        }
    }
}
'@
    Start-Process -FilePath $Shortcut
    $deadline = (Get-Date).AddSeconds(60)
    $handle = [IntPtr]::Zero
    while ($handle -eq [IntPtr]::Zero -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 500
        $window = @(Get-InstalledProcesses | Where-Object { $_.ProcessName -eq 'ag1s-desktop' -and $_.MainWindowHandle -ne [IntPtr]::Zero }) | Select-Object -First 1
        if ($null -ne $window) { $handle = $window.MainWindowHandle }
    }
    if ($handle -eq [IntPtr]::Zero) { $Problems.Add('the installed desktop showed no window within 60 s of opening its shortcut'); return }

    $large = 0; $small = 0
    while ((Get-Date) -lt $deadline) {
        $large = [Ag1Install.WindowIcon]::Of($handle, 1); $small = [Ag1Install.WindowIcon]::Of($handle, 0)
        if ($large -gt 0 -and $small -gt 0) { break }
        Start-Sleep -Milliseconds 500
    }
    Say "The desktop's window $handle has icon handles: large $large, small $small."
    if ($large -le 0 -or $small -le 0) { $Problems.Add("the desktop's window has no icon (large $large, small $small)") }
}

if ($OwnerStep) {
    try {
        Say "Install step started as $env:USERNAME, outside any app package; commit $Commit."
        Stop-InstalledCopy $true
        $installed = Invoke-Native (Join-Path $Payload 'ag1s.exe') @('setup', 'install') -TimeoutSeconds 300 -WorkingDirectory $Payload
        Say "ag1s setup install exited $($installed.ExitCode): $($installed.Output)"
        if ($installed.ExitCode -ne 0) { $Problems.Add("ag1s setup install exited $($installed.ExitCode): $($installed.Output)") }
        else {
            Test-Installation
            if ($CheckWindow) {
                Test-Window
                Stop-InstalledCopy $false
            }
        }
    }
    catch {
        $Problems.Add("the install step stopped: $($_.Exception.Message)")
        Say "Stopped: $($_.Exception.Message)"
    }
    finally {
        $json = [pscustomobject]@{ passed = ($Problems.Count -eq 0); problems = @($Problems); notes = @($Notes) } | ConvertTo-Json
        Set-Content -LiteralPath "$Result.part" -Value $json -Encoding UTF8
        Move-Item -LiteralPath "$Result.part" -Destination $Result -Force
    }
    exit 0
}

# ---------------------------------------------------------------------------------------------------------------------------------
# The part the caller runs.
# ---------------------------------------------------------------------------------------------------------------------------------

$Started = Get-Date
$LogDirectory = Join-Path $env:USERPROFILE 'AG1 Sharp\install-logs'
New-Item -ItemType Directory -Force -Path $LogDirectory | Out-Null
$Log = Join-Path $LogDirectory ('{0:yyyy-MM-dd_HH-mm-ss}.log' -f $Started)

function Log([string]$Text) {
    $line = '{0:HH:mm:ss}  {1}' -f (Get-Date), $Text
    Add-Content -LiteralPath $Log -Value $line -Encoding UTF8
    [Console]::Out.WriteLine($line)
}

function Get-Elapsed {
    $span = (Get-Date) - $Started
    '{0} min {1} s' -f [int][Math]::Floor($span.TotalMinutes), $span.Seconds
}

function Finish([bool]$Passed, [string]$Summary) {
    $line = '{0}  {1}; {2}; log: {3}' -f ($(if ($Passed) { 'PASS' } else { 'FAIL' })), $Summary, (Get-Elapsed), $Log
    Add-Content -LiteralPath $Log -Value $line -Encoding UTF8
    [Console]::Out.WriteLine($line)
    # The last 10 logs of this script are kept; nothing else in the folder is touched.
    Get-ChildItem -LiteralPath $LogDirectory -File | Where-Object { $_.Name -match '^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.log$' } |
        Sort-Object Name -Descending | Select-Object -Skip 10 | Remove-Item -Force
    if ($Passed) { exit 0 } else { exit 1 }
}

$full = ''
$short = 'unknown'
try {
    $env:MSBUILDDISABLENODEREUSE = '1'
    $head = Invoke-Native 'git' @('rev-parse', 'HEAD') -TimeoutSeconds 30
    if ($head.ExitCode -ne 0) { Finish $false "commit unknown: git rev-parse HEAD failed in $Repo" }
    $full = [regex]::Match($head.Output, '\b[0-9a-f]{40}\b').Value
    if ($full.Length -ne 40) { Finish $false "commit unknown: git rev-parse HEAD said '$($head.Output)'" }
    $short = $full.Substring(0, 7)
    $dirty = (Invoke-Native 'git' @('status', '--porcelain', '--untracked-files=no') -TimeoutSeconds 60).Output.Trim().Length -gt 0
    $built = "commit $short$(if ($dirty) { ' with uncommitted changes' })"
    Log "AG1 Sharp local install from $Repo, $built"

    Log 'Building and publishing (Ag1.Gate package) ...'
    $package = Invoke-Native 'dotnet' @('run', '--project', 'build/Ag1.Gate', '-c', 'Release', '--', 'package', '--out', 'artifacts/install/payload') -TimeoutSeconds 2400
    Add-Content -LiteralPath $Log -Value $package.Output -Encoding UTF8
    if ($package.ExitCode -ne 0) {
        $why = @($package.Output -split "`r?`n" | Where-Object { $_ -match '^FAIL|error' } | Select-Object -First 2) -join ' '
        Finish $false "$built did not build, nothing was installed: $why"
    }
    $productVersion = (Get-Item -LiteralPath (Join-Path $Payload 'ag1s.exe')).VersionInfo.ProductVersion
    if ($productVersion -notmatch "\+$full") { Finish $false "$built : the payload's ag1s.exe is version $productVersion, not this commit" }
    Log "Payload ready: $productVersion"

    # The install runs through Explorer, so that it is the person's own PATH, registry and Start menu, not a package's copy.
    $resultFile = Join-Path $Work 'install-step.json'
    $stepLog = Join-Path $Work 'install-step.log'
    foreach ($old in @($resultFile, "$resultFile.part", $stepLog)) { if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Force } }
    $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath, '-OwnerStep', '-Commit', $full, '-Result', $resultFile, '-StepLog', $stepLog, '-TurnWaitMinutes', $TurnWaitMinutes)
    if ($CheckWindow) { $arguments += '-CheckWindow' }
    $lnk = Join-Path $Work 'install-step.lnk'
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
    $link.TargetPath = $powershell
    $link.Arguments = (@($arguments) | ForEach-Object { ConvertTo-Argument ([string]$_) }) -join ' '
    $link.WorkingDirectory = $Work
    $link.WindowStyle = 7
    $link.Save()
    Log 'Installing through Explorer ...'
    & explorer.exe $lnk

    $limit = (Get-Date).AddMinutes($TurnWaitMinutes + 10)
    $startLimit = (Get-Date).AddSeconds(90)
    while (-not (Test-Path -LiteralPath $resultFile)) {
        if (-not (Test-Path -LiteralPath $stepLog) -and (Get-Date) -gt $startLimit) { Finish $false "$built was built, but Explorer did not start the install step within 90 s; nothing was installed" }
        if ((Get-Date) -gt $limit) { Finish $false "$built : the install step did not finish within $($TurnWaitMinutes + 10) min; it may still be running (see $stepLog)" }
        Start-Sleep -Seconds 2
    }

    if (Test-Path -LiteralPath $stepLog) { Add-Content -LiteralPath $Log -Value (Get-Content -LiteralPath $stepLog -Raw -Encoding UTF8).TrimEnd() -Encoding UTF8 }
    $outcome = Get-Content -LiteralPath $resultFile -Raw -Encoding UTF8 | ConvertFrom-Json
    $noted = @($outcome.notes)
    $note = $(if ($noted.Count -gt 0) { ' (' + ($noted -join '; ') + ')' } else { '' })
    if (-not $outcome.passed) { Finish $false "$built : $(@($outcome.problems) -join '; ')$note" }
    Finish $true "AG1 Sharp $($productVersion.Split('+')[0]), $built, installed in $Install and verified$note"
}
catch {
    Finish $false "commit $short : $($_.Exception.Message)"
}
