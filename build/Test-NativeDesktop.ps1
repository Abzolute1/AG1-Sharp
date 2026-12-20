# Called after a locked restore by Invoke-HostedGate, in a disposable standard account.
$ErrorActionPreference = 'Stop'
if ($env:USERNAME -notmatch '^ag1ci[0-9a-f]{10}$' -or
    [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64' -or
    [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Native desktop checks require the hosted x64 test account.'
}
$env:AG1S_OFFLINE = '1'
$env:AG1S_GATE_RUN = '1'
$env:AG1S_VM_FOREGROUND = '1'
$env:GIT_TERMINAL_PROMPT = '0'
$env:GCM_INTERACTIVE = 'Never'
$env:HTTPS_PROXY = $env:HTTP_PROXY = $env:ALL_PROXY = 'http://127.0.0.1:9'
$env:NO_PROXY = 'localhost,127.0.0.1,::1'
$env:RestoreSources = (Resolve-Path build/offline-feed).Path
$env:RestoreLockedMode = 'true'
$reports = (New-Item -ItemType Directory -Path 'artifacts/native-desktop').FullName
$tests = 'tests/Ag1.Desktop.UiTests'
$timing = 'artifacts/perf/P6-desktop.txt'
$security = 'tests/Ag1.Security.Windows.Tests'
foreach ($project in 'src/Ag1.Desktop', $tests, $security) {
    dotnet build $project -c Release --no-restore -v quiet -warnaserror
    if ($LASTEXITCODE) { throw "Native build failed for $project." }
}

function Test-NativeCase([string]$Label, [string]$Class, [switch]$Screen, [switch]$Keyboard) {
    $out = Join-Path (Get-Location).Path "artifacts/native-tests/$Label"
    "Testing $Label"
    $project = if ($Screen) { $security } else { $tests }
    $prefix = (Split-Path -Leaf $project) + '.'
    if ($Keyboard) {
        # The verifier embeds this same list and requires the individual theory rows.
        $cases = Join-Path $PSScriptRoot 'Ag1.Gate/NativeKeyboardCases.txt'
        $methods = @(Get-Content -LiteralPath $cases | Where-Object { $_.Trim() } |
            ForEach-Object { $_.Trim().Split('(')[0] } | Sort-Object -Unique)
        if (!$methods.Count) { throw 'Missing native keyboard tests.' }
        $selection = foreach ($method in $methods) { '--filter-method'; $prefix + $method }
    } else {
        $filter = if ($Screen) { '--filter-method' } else { '--filter-class' }
        $selection = @($filter, ($prefix + $Class))
    }
    dotnet test --project $project -c Release --no-build --report-trx --results-directory $out `
        --timeout 14m --long-running 90 --no-ansi -- @selection
    if ($LASTEXITCODE) { throw "Native $Label failed." }
    $files = @(Get-ChildItem -LiteralPath $out -File -Filter '*.trx')
    if ($files.Count -ne 1) { throw "Expected one TRX from $Label." }
    [IO.File]::Copy($files[0].FullName, (Join-Path $reports "$Label.trx"))
}

Test-NativeCase 'screen' 'Launcher.ScreenTests.A_contained_process_reads_nothing_of_the_painted_screen_that_the_user_reads' -Screen
Test-NativeCase 'keyboard' -Keyboard
# The acceptance exam measures again. Moving each sample ensures the next
# evaluation cannot inherit a stale result from the first one.
foreach ($label in 'cold-start', 'exam') {
    if (Test-Path -LiteralPath $timing) { throw 'Unexpected existing startup sample.' }
    Test-NativeCase $label 'Startup.ColdStartTests'
    Get-Content -LiteralPath $timing
    Move-Item -LiteralPath $timing -Destination (Join-Path $reports "$label.txt")
}
