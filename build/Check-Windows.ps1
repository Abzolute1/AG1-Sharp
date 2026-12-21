# Run a small group of existing regression tests in the release account.
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Journey','Close')][string]$Group)
$ErrorActionPreference = 'Stop'
if ((Get-Location).Path -ne (Split-Path -Parent $PSScriptRoot) -or $env:USERNAME -notmatch '^ag1ci[0-9a-f]{10}$') { throw 'Hosted test account required.' }
$env:AG1S_OFFLINE = '1'
$env:AG1S_GATE_RUN = '1'
$env:GIT_TERMINAL_PROMPT = '0'
$env:GCM_INTERACTIVE = 'Never'
$env:HTTPS_PROXY = $env:HTTP_PROXY = $env:ALL_PROXY = 'http://127.0.0.1:9'
$env:NO_PROXY = 'localhost,127.0.0.1,::1'
$env:RestoreSources = (Resolve-Path build/offline-feed).Path
$env:RestoreLockedMode = 'true'
$env:AG1S_DISPOSABLE_TEST_ACCOUNT = $env:USERNAME
$env:AG1S_UITESTS_OVER_FULL_SCREEN = '1'
if ($Group -eq 'Close') {
    foreach ($project in 'src/Ag1.Desktop','tests/Ag1.Desktop.UiTests') {
        dotnet build $project -c Release --no-restore -warnaserror -v quiet
        if ($LASTEXITCODE) { throw 'Close regression build failed.' }
    }
    $fail = 0
    $class = 'Ag1.Desktop.UiTests.Evidence.TodoReviewTests'
    $env:AG1S_VM_FOREGROUND = '1'
    foreach ($pass in 1..8) {
        $legacy = [int](($pass % 4) -in 1,0)
        $env:AG1S_COMPARE_LEGACY_CLOSE = "$legacy"
        $results = Join-Path (Get-Location).Path "artifacts/check-close-$pass"
        $output = @(dotnet test --project tests/Ag1.Desktop.UiTests -c Release --no-build --report-trx --results-directory $results --no-ansi --timeout 5m --long-running 90 -- --filter-class $class 2>&1)
        $code = $LASTEXITCODE
        $files = @(Get-ChildItem -LiteralPath $results -File -Filter '*.trx')
        if ($files.Count -ne 1) { throw 'Missing close report.' }
        $cases = @(([xml](Get-Content -LiteralPath $files[0].FullName -Raw)).TestRun.Results.UnitTestResult)
        $bad = @($cases | Where-Object { $_.outcome -ne 'Passed' })
        "Close pass $pass legacy $legacy with $($cases.Count) cases, $($bad.Count) failures, code $code"
        foreach ($case in $bad) {
            $stack = [string]$case.Output.ErrorInfo.StackTrace
            foreach ($hit in [regex]::Matches($stack,'(TodoReviewTests|DesktopApp)\.cs:line (\d+)')) {
                "Source $($hit.Groups[1].Value) line $($hit.Groups[2].Value)"
            }
            $message = [string]$case.Output.ErrorInfo.Message
            if ($message -match 'Focus test active (True|False), owner (True|False), edit (True|False), visible (True|False)') {
                "Focus test active $($Matches[1]) owner $($Matches[2]) edit $($Matches[3]) visible $($Matches[4])"
            }
            if ($message -match 'Close posted (True|False), original window still open (True|False)') {
                "Close posted $($Matches[1]), original window still open $($Matches[2])"
            }
        }
        if ($code -ne 0 -or $cases.Count -ne 2 -or $bad.Count -ne 0) { $fail++ }
    }
    if ($fail -ne 0) { throw "$fail close comparisons failed." }
    return
}
$installer = Get-Item -LiteralPath 'artifacts/candidate/AG1Sharp-Setup.exe'
if ((Get-FileHash -LiteralPath $installer.FullName).Hash -ine 'e33c27e6008c0af6d5a26040cc04b76894c84505910d3925da1c10ea09c15039' -or
    $installer.VersionInfo.ProductVersion -cne '0.1.2+12fdbb5ea2bf7629d854214a5c1699ca93059952') { throw 'Unexpected candidate installer.' }
if ((Test-Path -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AG1Sharp') -or
    (Get-Process -Name 'ag1s-host','ag1s-desktop','ag1s-setup' -ErrorAction SilentlyContinue)) { throw 'An empty test VM is required.' }
dotnet build tests/Ag1.Desktop.UiTests -c Release --no-restore -warnaserror -v quiet
if ($LASTEXITCODE) { throw 'Could not build the test driver.' }

$results = Join-Path (Get-Location).Path 'artifacts/check-first-message'
$class = 'Ag1.Desktop.UiTests.Shell.InstalledFirstMessageTests'
$project = 'tests/Ag1.Desktop.UiTests'
$start = [Diagnostics.ProcessStartInfo]::new('dotnet')
$start.WorkingDirectory = (Get-Location).Path
$start.UseShellExecute = $false
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$start.WindowStyle = 'Hidden'
foreach ($arg in 'test','--project',$project,'-c','Release','--no-build','--report-trx','--results-directory',$results,'--no-ansi','--timeout','10m','--long-running','80','--','--filter-class',$class) {
    $start.ArgumentList.Add($arg)
}
$process = [Diagnostics.Process]::Start($start)
try {
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    if (!$process.WaitForExit(660000)) {
        $process.Kill($true)
        throw 'The installed application test timed out.'
    }
    $code = $process.ExitCode
} finally {
    $process.Dispose()
}
$files = @(Get-ChildItem -LiteralPath $results -File -Filter '*.trx')
if ($files.Count -ne 1) { throw 'Expected exactly one report.' }
$cases = @(([xml](Get-Content -LiteralPath $files[0].FullName -Raw)).TestRun.Results.UnitTestResult)
if ($cases.Count -ne 1 -or $cases[0].testName -notlike '*Open_installer_then_pick_a_local_model_send_and_read_the_first_answer*') {
    throw 'The installed first message test did not run.'
}
if ($code -ne 0 -or $cases[0].outcome -ne 'Passed') {
    $stack = [string]$cases[0].Output.ErrorInfo.StackTrace
    foreach ($line in [regex]::Matches($stack,'InstalledFirstMessageTests[.]cs:line [0-9]+')) { $line.Value }
    throw "The installed first conversation failed, exit $code."
}
"Verified the installer, local model discovery, first reply and cleared composer in $($cases[0].duration)."
