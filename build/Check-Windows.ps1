# Run a small group of existing regression tests in the release account.
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Platform', 'Contained', 'Desktop', 'Gallery', 'Native', 'Journey','Application','Workflows','Panels','Receipts','Interaction','Motion','Standards')][string]$Group)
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
$failed = [Collections.Generic.List[string]]::new()
function Write-TestExcerpt([string]$Text) {
    $Text = $Text.Replace($env:USERNAME,'TEST_USER').Replace($env:USERPROFILE,'TEST_HOME')
    $Text = $Text -replace '(?i)(bearer |token|password|authorization|api.key|secret=).*','<omitted>'
    $Text = $Text -replace '##\[|::',' '
    '   ' + $Text.Substring(0,[Math]::Min($Text.Length,460))
}
function Invoke-RegressionCheck([string]$Project,[string[]]$Classes,[string]$Label,[switch]$Coverage) {
    $path = "tests/Ag1.$Project.Tests"
    if ($Project -eq 'Desktop.Ui') { $path = 'tests/Ag1.Desktop.UiTests' }
    if ($Project -eq 'Setup.Ui') { $path = 'tests/Ag1.Setup.UiTests' }
    "Starting $Label"
    $out = Join-Path (Get-Location).Path "artifacts/check-$Label"
    $options = @('test','--project',$path,'-c','Release','--report-trx','--results-directory',$out,'--no-ansi','--timeout','32m','--long-running','80','--output','Detailed')
    if ($Coverage) { $options += @('--coverage','--coverage-output-format','cobertura') }
    if ($Classes) {
        $options += '--'
        foreach ($class in $Classes) {
            $flag = if ($class.StartsWith('@')) { '--filter-method' } else { '--filter-class' }
            $options += @($flag, ((Split-Path -Leaf $path) + '.' + $class.TrimStart('@')))
        }
    }
    if ($Project -in 'Desktop.Ui','Desktop','ToolHost') {
        $minutes = if ($Label -eq 'PolishAuditTests') { 24 } elseif ($Label -eq 'TranscriptScrollTests') { 20 } elseif ($Label -eq 'CalmUiTests') { 14 } elseif ($Project -eq 'ToolHost') { 42 } elseif ($Project -eq 'Desktop') { 19 } else { 10 }
        $options[$options.IndexOf('32m')] = "${minutes}m"
        $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
        $start.WorkingDirectory = (Get-Location).Path
        $start.UseShellExecute = $false
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.WindowStyle = 'Hidden'
        foreach ($item in $options) {
            if ($item -eq '--report-trx' -and $Project -eq 'Desktop.Ui') { $start.ArgumentList.Add('--no-build') }
            $start.ArgumentList.Add($item)
        }
        $process = [Diagnostics.Process]::Start($start)
        try {
            $stdout = $process.StandardOutput.ReadToEndAsync()
            $stderr = $process.StandardError.ReadToEndAsync()
            if (!$process.WaitForExit(60000 * ($minutes + 1))) {
                "Deadline for $Label. Terminating its disposable test process tree."
                $process.Kill($true)
                $null = $process.WaitForExit(15000)
                $code = 124
            } else { $code = $process.ExitCode }
            $report = foreach ($reader in $stdout,$stderr) {
                if ($reader.Wait(12000)) { $reader.Result -split '\r?\n' }
                else { "A descendant retained a process stream in $Label" }
            }
        } finally { $process.Dispose() }
    } else {
        $report = @(dotnet @options 2>&1)
        $code = $LASTEXITCODE
    }
    $trx = Get-ChildItem -LiteralPath $out -File -Filter '*.trx' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($trx) {
        $result = ([xml](Get-Content -LiteralPath $trx.FullName -Raw)).TestRun.Results.UnitTestResult
        $problems = @($result | Where-Object outcome -ne 'Passed')
        "$Label $(@($result).Count) results, $($problems.Count) not passed, code $code"
        foreach ($item in $result | Sort-Object duration -Descending | Select-Object -First 3) {
            Write-TestExcerpt ("duration " + $item.duration + " " + ($item.testName -split '\(')[0])
        }
        foreach ($item in $problems | Select-Object -First 48) {
            Write-TestExcerpt $item.testName
            foreach ($line in $item.Output.ErrorInfo.Message -split '\r?\n' | Select-Object -First 8) { Write-TestExcerpt $line }
            foreach ($line in $item.Output.ErrorInfo.StackTrace -split '\r?\n' | Select-Object -First 4) { Write-TestExcerpt $line }
        }
        if ($code -eq 0 -and $result -and $problems.Count -eq 0) { return }
    }
    $failed.Add($Label)
    $report | ForEach-Object {
        if ($_ -match '(?:passed|failed) (Ag1[.][a-zA-Z0-9_.]+)') { $Matches[1] }
    } | Select-Object -Last 12 | ForEach-Object { Write-TestExcerpt $_ }
    foreach ($line in $report | Where-Object { "$_" -match 'error [A-Z]|^failed |long.running|timeout|^  (failed|total|skipped|duration):|^.*Exception:' } | Select-Object -Last 22) { Write-TestExcerpt "$line" }
}
"Interactive $([Environment]::UserInteractive), session $([Diagnostics.Process]::GetCurrentProcess().SessionId), cores $([Environment]::ProcessorCount), Windows $([Environment]::OSVersion.Version)"
switch ($Group) {
    Standards {
        Invoke-RegressionCheck Journal @('Architecture.SourceRulesTests') SourceChecks
        Invoke-RegressionCheck Security.Windows @('Launcher.ScreenTests','Launcher.ChildCommandTests') ScreenChecks
    }
    Receipts {
        Invoke-RegressionCheck ToolHost @('Tools.OutputStreamsTests','Tools.FileTests','Tools.ChangedFileTests') stream
        Invoke-RegressionCheck Host @('Ipc.UndoMethodTests') undo
        Invoke-RegressionCheck Kernel @('Context.RetrievalTests','Undo.UndoTests') retrieval
        Invoke-RegressionCheck Providers @('OpenAi.StreamTests') streams
        Invoke-RegressionCheck Kernel @('Turns.EmptyLocalReplyTests','Turns.DecisionOfferTests','Goals.GoalDriverTests','Context.PromptPrefixTests') continuation
    }
    Journey {
        $env:AG1S_DISPOSABLE_TEST_ACCOUNT = $env:USERNAME
        $env:AG1S_UITESTS_OVER_FULL_SCREEN = '1'
        $installer = Get-Item -LiteralPath 'artifacts/candidate/AG1Sharp-Setup.exe'
        if ((Get-FileHash -LiteralPath $installer.FullName).Hash -ine '3c8525c7ff2d3db3a96e73a14af3ad2762bc7c9f4b51d2db6a48dd7921d8edc1' -or
            $installer.VersionInfo.ProductVersion -cne '0.1.1+4ccdcdc4971fcc875302c55e082ed3eaa06a0750') { throw 'Unexpected candidate installer.' }
        if ((Test-Path -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AG1Sharp') -or
            (Get-Process -Name 'ag1s-host','ag1s-desktop','ag1s-setup' -ErrorAction SilentlyContinue)) { throw 'An empty test VM is required.' }
        dotnet build tests/Ag1.Desktop.UiTests -c Release --no-restore -warnaserror -v quiet
        if ($LASTEXITCODE) { throw 'Could not build the test driver.' }
        Invoke-RegressionCheck Desktop.Ui @('Shell.InstalledFirstMessageTests') first-message
    }
    Platform {
        Invoke-RegressionCheck Security.Windows @('Launcher.CommandJobTests') CommandJobs
        foreach ($n in 1..8) {
            $env:AG1S_STATUS_DIAGNOSTIC = Join-Path (Get-Location).Path "artifacts/check-response-$n.txt"
            Invoke-RegressionCheck Host @('Exam.ExamB12Tests') "Response$n" -Coverage:($n % 2 -eq 1)
            if (Test-Path -LiteralPath $env:AG1S_STATUS_DIAGNOSTIC) {
                foreach ($line in Get-Content -LiteralPath $env:AG1S_STATUS_DIAGNOSTIC) {
                    if ($line -match '^Timings [a-zA-Z0-9 .,=/-]+$') { Write-TestExcerpt $line } else { throw 'Unexpected numeric diagnostic' }
                }
            }
        }
    }
    Contained {
        Invoke-RegressionCheck Security.Windows @('Launcher.ChildCommandTests') inputs
        Invoke-RegressionCheck ToolHost @() toolhost -Coverage
    }
    Desktop {
        Invoke-RegressionCheck Desktop @() presentation -Coverage
    }
    Workflows {
        dotnet build src/Ag1.Installer -c Release --no-restore -warnaserror -v quiet
        if ($LASTEXITCODE) { throw 'Installer build.' }
        Invoke-RegressionCheck Setup.Ui @() SetupScreens
    }
    { $_ -in 'Native', 'Gallery','Application','Panels','Interaction','Motion' } {
        # Windows 11 on a disposable VM. This child account has its own desktop data.
        $env:AG1S_UITESTS_OVER_FULL_SCREEN = '1'
        foreach ($config in 'Release','Debug') {
            dotnet build src/Ag1.Desktop/Ag1.Desktop.csproj -c $config --no-restore -v quiet
            if ($LASTEXITCODE) { throw 'Could not build Desktop.' }
        }
        $root = Join-Path (Get-Location).Path 'artifacts/screenshots'
        $env:AG1_APPROVAL_OUT = Join-Path $root 'approval'
        $env:AG1_KEEP_SERVER_OUT = Join-Path $root 'keep-server'
        $env:AG1_MEMORY_OUT = Join-Path $root 'memory'
        $env:AG1_PREVIEW_TABS_OUT = Join-Path $root 'preview-tabs'
        foreach ($name in 'approval','keep-server','memory','preview-tabs') {
            $null = [IO.Directory]::CreateDirectory((Join-Path $root $name))
        }
        dotnet build tests/Ag1.Desktop.UiTests -c Release --no-restore -warnaserror -v quiet
        if ($LASTEXITCODE) { throw 'Could not build the desktop tests.' }
        $classes = switch ($Group) {
            'Motion' { @('Conversation.TranscriptScrollTests') }
            'Interaction' { @('@Conversation.ConversationUiTests.Earlier_turns_are_read_on_request') }
            'Application' { @('Calm.CalmUiTests','Conversation.TranscriptScrollTests') }
            'Panels' { @('Calm.CalmUiTests','@Evidence.PolishAuditTests.The_shell_at_every_size') }
            'Gallery' { @('Evidence.ApprovalCardScreenshotTests','Evidence.PreviewTabsReviewTests','Evidence.SettingsScreenshotTests','@Evidence.ScreenshotTests.The_workspaces_page_lists_the_hosts_workspaces_and_the_tiers_and_a_window_that_is_not_an_owner_changes_nothing','Preview.MockupUiTests') }
            default { @('Shell.StartUiTests','Evidence.TranscriptScreenshotTests','Evidence.SettingsScreenshotTests','Evidence.StartScreenshotTests','Conversation.ImageOwnerUiTests') }
        }
        foreach ($class in $classes) {
            $label = if ($class.StartsWith('@')) { ($class -split '\.')[1] + '-' + ($class -split '\.')[-1].Substring(0,15).TrimEnd('_') } else { ($class -split '\.')[-1] }
            Invoke-RegressionCheck Desktop.Ui @($class) $label
        }
        if ($Group -eq 'Interaction') {
            foreach ($round in 1..4) {
                Invoke-RegressionCheck Desktop.Ui @('@Conversation.ConversationUiTests.Earlier_turns_are_read_on_request') "ScrollEarlier$round"
            }
            Invoke-RegressionCheck Desktop.Ui @('@Evidence.PolishAuditTests.Every_Settings_page_at_every_size') 'PolishAuditTests'
        }
        if ($Group -eq 'Gallery') {
            Invoke-RegressionCheck Desktop.Ui @('Preview.MockupUiTests') BoardSecondRun
        }
    }
}
if ($failed.Count) { throw "Check the results of $($failed -join ', ')." }
