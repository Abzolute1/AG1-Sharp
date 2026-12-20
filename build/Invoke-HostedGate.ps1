#Requires -Version 7.2
# Hosted Windows images disable UAC. A restricted administrator still reports
# TokenIsElevated to the real child-process verifier. Use an expiring standard
# account only on the disposable hosted VM. Never change the verifier or UAC.
[CmdletBinding()]
param(
    [switch]$Release,
    [ValidateSet('P8', 'P5', 'DesktopX64', 'Arm64', 'Platform', 'Contained', 'Desktop', 'Gallery', 'Native', 'TurnChecks', 'Journey','Application','Workflows','Panels','Receipts','Interaction','Motion','Standards')]
    [string]$Phase = 'P8',
    [switch]$Diagnostics,
    [string]$DesktopEvidence,
    [guid]$RunId = [guid]::Empty
)

$ErrorActionPreference = 'Stop'
$child = $RunId -ne [guid]::Empty
if (!$IsWindows -or (!$child -and ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted'))) {
    throw 'Use dotnet run --project build/Ag1.Gate -c Release -- run P8 in a standard Windows terminal.'
}

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $root
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$administrator = [Security.Principal.WindowsPrincipal]::new($identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (!$child) {
    if ($env:GITHUB_WORKSPACE -ne $root -or !(Test-Path -LiteralPath (Join-Path $root '.git')) -or
        $env:GITHUB_RUN_ID -notmatch '^[0-9]+$' -or $env:RUNNER_OS -ne 'Windows') {
        throw 'An Actions checkout on the hosted Windows image is required.'
    }
    $RunId = [guid]::NewGuid()
    $Diagnostics = $env:GITHUB_REF_TYPE -eq 'branch'
    if ($Phase -eq 'P8') {
        $revision = git rev-parse HEAD
        $DesktopEvidence = $env:AG1_NATIVE_JOB
        if ($LASTEXITCODE -or $revision -cne $env:GITHUB_SHA -or
            $DesktopEvidence -cnotmatch '^[0-9]+[.][a-f0-9]{40}([.][A-F0-9]{64}){6}$' -or
            !$DesktopEvidence.StartsWith("$env:GITHUB_RUN_ID.$revision.", [StringComparison]::Ordinal)) {
            throw 'Native x64 desktop results from this workflow run and commit are required.'
        }
    }
}
$name = 'ag1ci' + $RunId.ToString('N').Substring(0, 10)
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
    if ($child) {
        if ($identity.Name.Split('\')[-1] -ne $name -or [IO.Path]::GetFileName($env:USERPROFILE) -ne $name) {
            throw 'The disposable test profile did not load.'
        }
        # Keep the fixture directories inside this user profile even when the runner's
        # process environment names a system-wide temp folder with different inheritance.
        $local = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
        if (!$local -or !$local.StartsWith($env:USERPROFILE + '\', [StringComparison]::OrdinalIgnoreCase)) {
            throw 'The disposable user has no private local application directory.'
        }
        $scratch = [IO.Directory]::CreateDirectory((Join-Path $local 'AG1GateTemp'))
        $env:TEMP = $scratch.FullName
        $env:TMP = $scratch.FullName
        # The new standard account runs in the disposable runner's interactive session.
        # Its notification state may be busy even though this VM has no owner at the screen.
        # A developer running the gate locally retains the usual full-screen guard.
        if ($Phase -in 'P8', 'DesktopX64') {
            $env:AG1S_UITESTS_OVER_FULL_SCREEN = '1'
        }
        "Test temp file system: $([IO.DriveInfo]::new($scratch.Root.FullName).DriveFormat)"
        # Only the disposable user's profile trusts this one checkout, which belongs to the runner.
        git config --global --add safe.directory $root
        if ($LASTEXITCODE) { throw 'Could not mark the runner checkout as trusted for the test user.' }
    }
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    # Restore with the same identity that will replace project.assets.json in the offline gate.
    'Preparing the locked packages as a standard user.'
    dotnet restore Ag1.slnx --locked-mode -v quiet
    if ($LASTEXITCODE) { throw 'Solution restore failed.' }
    if ($Phase -in 'Platform', 'Contained', 'Desktop', 'Gallery', 'Native', 'Journey','Application','Workflows','Panels','Receipts','Interaction','Motion','Standards') {
        & (Join-Path $PSScriptRoot 'Check-Windows.ps1') -Group $Phase
        return
    }
    if ($Phase -eq 'DesktopX64') {
        & (Join-Path $PSScriptRoot 'Test-NativeDesktop.ps1')
        return
    }
    if ($Phase -eq 'P8') {
        if (!$DesktopEvidence) { throw 'The standard user received no native desktop evidence.' }
        $env:AG1S_DESKTOP_EVIDENCE = $DesktopEvidence
    }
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
    if ($Diagnostics) { $arguments += '--keep-going' }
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

# The parent uses a fresh local account for this job alone. No credentials
# go on the command line, in a workflow variable, or into the checkout.
New-Item -ItemType Directory -Path $folder | Out-Null
$password = [Security.SecureString]::new()
$random = [Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
foreach ($character in ('Qa1!' + [Convert]::ToBase64String($random)).ToCharArray()) {
    $password.AppendChar($character)
}
[Array]::Clear($random)
$password.MakeReadOnly()
$user = $null
try {
    $user = New-LocalUser -Name $name -Password $password -AccountExpires (Get-Date).AddHours(6) -Description 'Temporary AG1 CI test user'
    $users = Get-LocalGroup -SID 'S-1-5-32-545'
    if ($user.SID.Value -notin (Get-LocalGroupMember -Group $users).SID.Value) {
        Add-LocalGroupMember -Group $users -Member $user
    }
    # Only the job checkout needs to be writable. Child files inherit this rule.
    $rule = [Security.AccessControl.FileSystemAccessRule]::new($user.SID, 'Modify', 'ContainerInherit,ObjectInherit', 'None', 'Allow')
    $acl = Get-Acl -LiteralPath $root
    $acl.AddAccessRule($rule)
    Set-Acl -LiteralPath $root -AclObject $acl

    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME 'pwsh.exe'))
    $start.WorkingDirectory = $root
    $start.UserName = $name
    $start.Domain = '.'
    $start.Password = $password
    $start.LoadUserProfile = $true
    $start.UseShellExecute = $false
    $start.WindowStyle = 'Hidden'
    # Leave Environment untouched so Windows uses the test profile's environment.
    foreach ($arg in '-NoProfile', '-NonInteractive', '-WindowStyle', 'Hidden', '-File', $PSCommandPath, '-RunId', "$RunId", '-Phase', $Phase) {
        $start.ArgumentList.Add($arg)
    }
    if ($Release) { $start.ArgumentList.Add('-Release') }
    if ($Diagnostics) { $start.ArgumentList.Add('-Diagnostics') }
    if ($DesktopEvidence) {
        $start.ArgumentList.Add('-DesktopEvidence')
        $start.ArgumentList.Add($DesktopEvidence)
    }
    $runner = [Diagnostics.Process]::Start($start)
    try {
        $elapsed = [Diagnostics.Stopwatch]::StartNew()
        $printed = 0
        while ($true) {
            $complete = $runner.HasExited
            if (Test-Path -LiteralPath $log) {
                $lines = @(Get-Content -LiteralPath $log)
                while ($printed -lt $lines.Count) { $lines[$printed++] }
            } elseif ($elapsed.Elapsed.TotalMinutes -gt 1) {
                throw 'The standard user process never started.'
            }
            if ($complete) { break }
            if ($elapsed.Elapsed.TotalMinutes -gt 315) { throw 'The standard user checks timed out.' }
            [void]$runner.WaitForExit(2000)
        }
        if ($runner.ExitCode -ne 0 -or !(Test-Path -LiteralPath $done) -or [IO.File]::ReadAllText($done) -ne '0') {
            throw "The standard user gate failed (exit $($runner.ExitCode))."
        }
    } finally {
        $runner.Dispose()
    }
} finally {
    $password.Dispose()
    if ($null -ne $user) { Remove-LocalUser -SID $user.SID }
}
