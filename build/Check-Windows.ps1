# Run a small group of existing regression tests in the release account.
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Platform', 'Contained', 'Desktop', 'Gallery', 'Native', 'Journey','Application','Workflows','Panels')][string]$Group)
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
        foreach ($class in $Classes) { $options += @('--filter-class', ((Split-Path -Leaf $path) + '.' + $class)) }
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
    if ($Label -eq 'nodeconsole') {
        foreach ($line in $report | Where-Object { "$_" -like '*Launch * seconds=*' } | Select-Object -First 12) { Write-TestExcerpt "$line" }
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
    Journey {
        $env:AG1S_DISPOSABLE_TEST_ACCOUNT = $env:USERNAME
        $env:AG1S_UITESTS_OVER_FULL_SCREEN = '1'
        $installer = Get-Item -LiteralPath 'artifacts/candidate/AG1Sharp-Setup.exe'
        if ((Get-FileHash -LiteralPath $installer.FullName).Hash -ine 'ddc44770e8e956711b609cce4575788d68e5c0721ed31aee5da324484a432b16' -or
            $installer.VersionInfo.ProductVersion -cne '0.1.1+0d3c7357302acda86d33d9d78650143485dc2a86') { throw 'Unexpected candidate installer.' }
        if ((Test-Path -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AG1Sharp') -or
            (Get-Process -Name 'ag1s-host','ag1s-desktop','ag1s-setup' -ErrorAction SilentlyContinue)) { throw 'An empty test VM is required.' }
        dotnet build tests/Ag1.Desktop.UiTests -c Release --no-restore -warnaserror -v quiet
        if ($LASTEXITCODE) { throw 'Could not build the test driver.' }
        Invoke-RegressionCheck Desktop.Ui @('Shell.InstalledFirstMessageTests') first-message
    }
    Platform {
        foreach ($n in 1..3) {
            Invoke-RegressionCheck Security.Windows @('Launcher.ScreenTests') "screen$n" -Coverage
        }
        Invoke-RegressionCheck Host @('LocalModels.LlamaDownloadTests','Ipc.DevSwitchHostTests','Images.ChatImageProviderTests','Images.ConversationImageToolTests','Images.StudioPipeTests','Images.StudioServiceTests') host -Coverage
    }
    Contained {
        Invoke-RegressionCheck ToolHost @('Contained.ToolchainBuildTests','Contained.TestVerifierTests') dotnetcache -Coverage
        Invoke-RegressionCheck ToolHost @('Contained.NodeConsoleChecks') nodeconsole -Coverage
        Invoke-RegressionCheck ToolHost @('Tools.RepoTests','Contained.TierTests','Contained.NodeChildProcessTests') isolated -Coverage
    }
    Desktop {
        Invoke-RegressionCheck Desktop @() desktop -Coverage
    }
    { $_ -in 'Native', 'Gallery','Application','Workflows','Panels' } {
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
            'Application' { @('Accessibility.AutomationTreeTests','Approvals.ApprovalDialogTests','Calm.CalmUiTests','Conversation.ConversationUiTests','Conversation.SvgDrawingUiTests','Conversation.ThinkingFoldUiTests','Conversation.ThinkingWindowUiTests','Conversation.TranscriptScrollTests','Shell.CaptionButtonsUiTests','Shell.FolderChooserUiTests','Shell.GoalUiTests','Shell.HelloUiTests','Shell.SecretsUiTests','Shell.ShellUiTests','Shell.SingleInstanceUiTests','TaskPane.WorkStopUiTests','Theme.ThemeChoiceUiTests') }
            'Workflows' { @('Ownership.DesktopOwnerTests','Parity.ParityJournalTests','Parity.ParityTests','Preview.BoardOwnerUiTests','Preview.BoardPickPictureUiTests','Preview.BoardPictureTests','Preview.BoardSurfaceUiTests','Preview.BoardUiTests','Preview.MockupPromptFocusUiTests','Preview.MockupPromptUiTests','Preview.MockupUiTests','Preview.PreviewAgainUiTests','Preview.PreviewKeysUiTests','Preview.PreviewPictureUiTests','Preview.PreviewScriptPolicyUiTests','Preview.PreviewUiTests') }
            'Panels' { @('Evidence.AnswerPictureScreenshotTests','Evidence.ApprovalCardScreenshotTests','Evidence.ApprovalScreenshotTests','Evidence.BoardSurfaceReviewTests','Evidence.ChromeScreenshotTests','Evidence.DecisionCardReviewTests','Evidence.KeepServerScreenshotTests','Evidence.LongTranscriptTests','Evidence.MemoriesScreenshotTests','Evidence.MenuScreenshotTests','Evidence.MockupReviewTests','Evidence.OutputsPanelTests','Evidence.PastedTextUiTests','Evidence.PlanOfferReviewTests','Evidence.PlanTabReviewTests','Evidence.PreviewTabsReviewTests','Evidence.ScreenshotTests','Evidence.SessionBoardTests','Evidence.SettingsBackendsUsageBoardTests','Evidence.SettingsBehaviourBoardTests','Evidence.SettingsBoardTests','Evidence.SettingsConnectionsBoardTests','Evidence.SheetScreenshotTests','Evidence.ShellScreenshotTests','Evidence.SkillsReviewTests','Evidence.TodoReviewTests','Evidence.WiringBoardTests') }
            'Gallery' { @('Evidence.SettingsScreenshotTests','Preview.MockupUiTests') }
            default { @('Shell.StartUiTests','Evidence.TranscriptScreenshotTests','Evidence.SettingsScreenshotTests','Evidence.StartScreenshotTests','Conversation.ImageOwnerUiTests') }
        }
        foreach ($class in $classes) {
            $label = ($class -split '\.')[-1]
            Invoke-RegressionCheck Desktop.Ui @($class) $label
        }
        if ($Group -eq 'Gallery') {
            Invoke-RegressionCheck Desktop.Ui @('Preview.MockupUiTests') BoardSecondRun
        }
        if ($Group -eq 'Workflows') {
            dotnet build src/Ag1.Installer -c Release --no-restore -warnaserror -v quiet
            if ($LASTEXITCODE) { throw 'Installer build.' }
            Invoke-RegressionCheck Setup.Ui @() SetupScreens
        }
    }
}
if ($failed.Count) { throw "Check the results of $($failed -join ', ')." }
