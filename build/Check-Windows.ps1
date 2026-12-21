# Run a small group of existing regression tests in the release account.
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Journey','Board')][string]$Group)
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
if ($Group -eq 'Board') {
    foreach ($config in 'Release','Debug') {
        dotnet build src/Ag1.Desktop/Ag1.Desktop.csproj -c $config --no-restore -warnaserror -v quiet
        if ($LASTEXITCODE) { throw 'Desktop build failed.' }
    }
    dotnet build tests/Ag1.Desktop.UiTests -c Release --no-restore -warnaserror -v quiet
    if ($LASTEXITCODE) { throw 'Desktop test build failed.' }
    $class = 'Ag1.Desktop.UiTests.Preview.MockupUiTests'
    $failures = 0
    foreach ($pass in 1..13) {
        if ($pass -eq 13) { $class = 'Ag1.Desktop.UiTests.Preview.MockupPromptUiTests' }
        $results = Join-Path (Get-Location).Path "artifacts/check-board-$pass"
        $output = @(dotnet test --project tests/Ag1.Desktop.UiTests -c Release --no-build --report-trx --results-directory $results --no-ansi --timeout 10m --long-running 120 -- --filter-class $class 2>&1)
        $code = $LASTEXITCODE
        $files = @(Get-ChildItem -LiteralPath $results -File -Filter '*.trx')
        if ($files.Count -ne 1) { throw 'Missing board report.' }
        $cases = @(([xml](Get-Content -LiteralPath $files[0].FullName -Raw)).TestRun.Results.UnitTestResult)
        $bad = @($cases | Where-Object { $_.outcome -ne 'Passed' })
        "Board pass $pass with $($cases.Count) cases, $($bad.Count) failures, code $code"
        foreach ($case in $bad) {
            $stack = [string]$case.Output.ErrorInfo.StackTrace
            foreach ($hit in [regex]::Matches($stack,'(BoardHand|MockupUiTests)\.cs:line (\d+)')) {
                "Source $($hit.Groups[1].Value) line $($hit.Groups[2].Value)"
            }
            $message = [string]$case.Output.ErrorInfo.Message
            if ($message -match 'board never showed [^;]+; its page is (\d+) by (\d+)') {
                "Board condition timed out at $($Matches[1]) by $($Matches[2])"
            }
        }
        if ($code -ne 0 -or $cases.Count -ne 1 -or $bad.Count -ne 0) { $failures++ }
    }
    if ($failures -ne 0) { throw "$failures board passes failed." }
    return
}
$installer = Get-Item -LiteralPath 'artifacts/candidate/AG1Sharp-Setup.exe'
if ((Get-FileHash -LiteralPath $installer.FullName).Hash -ine '8c43729f28e79983f1a35387c5e21596ec6dfd4a30d49fa70e108c31f6d43bc9' -or
    $installer.VersionInfo.ProductVersion -cne '0.1.2+fd92253b6b27843a5a80dad3ab732cec4a0a24a0') { throw 'Unexpected candidate installer.' }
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
