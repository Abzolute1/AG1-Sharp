# Run a small group of existing regression tests in the release account.
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Permissions','Commands','Interface', 'Payload', 'Performance', 'Platform', 'Installer', 'Shell', 'Chat', 'Native', 'Boards', 'Gallery', 'Sessions', 'Preview')][string]$Group)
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
    $options = @('test','--project',$path,'-c','Release','--report-trx','--results-directory',$out,'--no-ansi','--timeout','32m','--long-running','80')
    if ($Coverage) { $options += @('--coverage','--coverage-output-format','cobertura') }
    if ($Classes) {
        $options += '--'
        foreach ($class in $Classes) { $options += @('--filter-class', ((Split-Path -Leaf $path) + '.' + $class)) }
    }
    if ($Project -eq 'Desktop.Ui') {
        $minutes = if ($Label -eq 'PolishAuditTests') { 24 } else { 7 }
        $options[$options.IndexOf('32m')] = "${minutes}m"
        $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
        $start.WorkingDirectory = (Get-Location).Path
        $start.UseShellExecute = $false
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.WindowStyle = 'Hidden'
        foreach ($item in $options) {
            if ($item -eq '--report-trx') { $start.ArgumentList.Add('--no-build') }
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
    foreach ($line in $report | Where-Object { "$_" -match 'error [A-Z]|^failed |long.running|timeout|^  (failed|total|skipped|duration):|^.*Exception:' } | Select-Object -Last 22) { Write-TestExcerpt "$line" }
}
"Interactive $([Environment]::UserInteractive), session $([Diagnostics.Process]::GetCurrentProcess().SessionId), cores $([Environment]::ProcessorCount), Windows $([Environment]::OSVersion.Version)"
$folder = [IO.Directory]::CreateTempSubdirectory('ag1-check-')
try {
    $acl = Get-Acl -LiteralPath $folder.FullName
    "Test folder inheritance $($acl.AreAccessRulesProtected) user owner $($acl.Owner.EndsWith('\'+$env:USERNAME))"
    foreach ($rule in $acl.Access) {
        $kind = if ($rule.IdentityReference.Value.EndsWith('\'+$env:USERNAME)) { 'owner' } elseif ($rule.IdentityReference.Value.StartsWith('BUILTIN\') -or $rule.IdentityReference.Value.StartsWith('NT AUTHORITY\')) { $rule.IdentityReference.Value } else { 'other' }
        "  $kind $($rule.FileSystemRights) inherited=$($rule.IsInherited) flags=$($rule.InheritanceFlags)"
    }
} finally { $folder.Delete() }
switch ($Group) {
    Payload {
        dotnet run --project build/Ag1.Gate -c Release --no-restore -- package --out artifacts/release/payload
        if ($LASTEXITCODE) {
            foreach ($item in Get-ChildItem -Path artifacts/gates -Recurse -File -Filter '*.log' -ErrorAction SilentlyContinue) {
                foreach ($line in Get-Content -LiteralPath $item.FullName | Where-Object { $_ -match 'error |failed' } | Select-Object -First 3) {
                    Write-TestExcerpt $line
                }
            }

            throw 'Packaging failed.'
        }

        $exe = (Resolve-Path 'artifacts/release/payload/ag1s.exe').Path
        & $exe --version
        if ($LASTEXITCODE) { throw 'CLI version check failed.' }
    }
    Performance {
        Invoke-RegressionCheck Kernel @('Context.CompileScalingTests') performance -Coverage
        foreach ($mode in 'steady','canonical') {
            if (Test-Path "artifacts/perf/context-$mode.txt") { Get-Content "artifacts/perf/context-$mode.txt" }
        }
    }
    Platform {
        dotnet publish src/Ag1.Probe/Ag1.Probe.csproj -c Release -r win-x64 -o artifacts/x64-probe -v quiet
        if ($LASTEXITCODE) { throw 'x64 probe publish failed.' }
        $env:AG1S_PROBE_PATH = (Resolve-Path 'artifacts/x64-probe/ag1s-probe.exe').Path
        try {
            Invoke-RegressionCheck Probe @('Probe.ControlTests','Probe.T1Tests','Probe.T2Tests','Probe.T3Tests','Probe.CleanlinessTests') controls -Coverage
        } finally { Remove-Item Env:AG1S_PROBE_PATH }
        Invoke-RegressionCheck ToolHost @('Contained.CommandLimitTests','Contained.VolumeRootTests') commands -Coverage
        Invoke-RegressionCheck Host @('Skills.SkillSessionTests','Sessions.StandardContainmentTests','Ipc.PlanReadTests') host -Coverage
        Invoke-RegressionCheck Security.Windows @('Profiles.ProfileTests','Grants.InheritanceTests','Grants.GrantTests','Grants.LargeTreeTests','Launcher.EnvironmentTests','Launcher.PositiveControlsTests','Launcher.OutsideReadsTests','Launcher.InboundTests') permission -Coverage
    }
    Installer {
        dotnet build src/Ag1.Installer/Ag1.Installer.csproj -c Release --no-restore -v quiet
        if ($LASTEXITCODE) { throw 'Could not build the installer.' }
        Invoke-RegressionCheck Setup @() setup -Coverage
        Invoke-RegressionCheck Setup.Bundle @() bundle -Coverage
        Invoke-RegressionCheck Setup.Ui @() installer
    }
    Permissions {
        Invoke-RegressionCheck Security.Windows @('Profiles.ProfileTests','Grants.InheritanceTests','Grants.GrantTests','Grants.LargeTreeTests','Launcher.EnvironmentTests','Launcher.PositiveControlsTests','Launcher.OutsideReadsTests','Launcher.InboundTests') permission -Coverage
        Invoke-RegressionCheck Tools @('Text.TextHelperTests','Catalog.RenderTests') helpers -Coverage
    }
    Commands {
        Invoke-RegressionCheck ToolHost @('Contained.CommandLimitTests','Contained.VolumeRootTests') commands -Coverage
        Invoke-RegressionCheck Host @('Skills.SkillSessionTests','Sessions.StandardContainmentTests','Ipc.PlanReadTests') host -Coverage
        Invoke-RegressionCheck Cli @() cli -Coverage
    }
    Shell {
        Invoke-RegressionCheck Desktop @() desktop -Coverage
        1..10 | ForEach-Object { Invoke-RegressionCheck Desktop @('Shell.OpenRowTests') "session$_" -Coverage }
        Invoke-RegressionCheck Contracts @() contracts -Coverage
    }
    { $_ -in 'Chat', 'Native', 'Boards', 'Gallery', 'Sessions', 'Preview', 'Interface' } {
        # Windows 11 on a disposable VM. This child account has its own desktop data.
        $env:AG1S_UITESTS_OVER_FULL_SCREEN = '1'
        $env:AG1S_VM_FOREGROUND = '1'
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
        $cases = @{
            Chat = @(
                'Conversation.ConversationUiTests',
                'Approvals.ApprovalDialogTests',
                'Calm.CalmUiTests',
                'Conversation.ImageEditorUiTests',
                'Conversation.ImageOwnerUiTests',
                'Conversation.SvgDrawingUiTests',
                'Conversation.ThinkingFoldUiTests',
                'Conversation.ThinkingWindowUiTests',
                'Conversation.TranscriptScrollTests',
                'TaskPane.WorkStopUiTests'
            )
            Native = @(
                'Preview.PreviewUiTests',
                'Preview.BoardOwnerUiTests',
                'Preview.BoardPickPictureUiTests',
                'Preview.BoardPictureTests',
                'Preview.BoardSurfaceUiTests',
                'Preview.BoardUiTests',
                'Preview.MockupPromptFocusUiTests',
                'Preview.MockupPromptUiTests',
                'Preview.MockupUiTests',
                'Preview.PreviewAgainUiTests',
                'Preview.PreviewKeysUiTests',
                'Preview.PreviewPictureUiTests',
                'Preview.PreviewScriptPolicyUiTests'
            )
            Boards = @(
                'Evidence.SheetScreenshotTests',
                'Evidence.AnswerPictureScreenshotTests',
                'Evidence.ApprovalCardScreenshotTests',
                'Evidence.ApprovalScreenshotTests',
                'Evidence.ChromeScreenshotTests',
                'Evidence.KeepServerScreenshotTests',
                'Evidence.MemoriesScreenshotTests',
                'Evidence.MenuScreenshotTests',
                'Evidence.ScreenshotTests',
                'Evidence.SessionBoardTests',
                'Evidence.ShellScreenshotTests',
                'Evidence.StartScreenshotTests',
                'Evidence.TranscriptScreenshotTests',
                'Evidence.WiringBoardTests'
            )
            Gallery = @(
                'Evidence.OutputsPanelTests',
                'Evidence.SettingsConnectionsBoardTests',
                'Evidence.PolishAuditTests',
                'Evidence.SettingsBackendsUsageBoardTests',
                'Evidence.SettingsBehaviourBoardTests',
                'Evidence.SettingsBoardTests',
                'Evidence.SettingsScreenshotTests'
            )
            Interface = @(
                'Evidence.TodoReviewTests',
                'Evidence.BoardSurfaceReviewTests',
                'Evidence.DecisionCardReviewTests',
                'Evidence.LongTranscriptTests',
                'Evidence.MockupReviewTests',
                'Evidence.PastedTextUiTests',
                'Evidence.PlanOfferReviewTests',
                'Evidence.PlanTabReviewTests',
                'Evidence.PreviewTabsReviewTests',
                'Evidence.SkillsReviewTests'
            )
            Sessions = @(
                'Parity.ParityTests',
                'Accessibility.AutomationTreeTests',
                'Accessibility.KeyboardTests',
                'Ownership.DesktopOwnerTests',
                'Parity.ParityJournalTests',
                'Settings.SettingsFocusUiTests',
                'Shell.CaptionButtonsUiTests',
                'Shell.FolderChooserUiTests',
                'Shell.GoalUiTests',
                'Shell.HelloUiTests',
                'Shell.SecretsUiTests',
                'Shell.ShellUiTests',
                'Shell.SingleInstanceUiTests',
                'Shell.StartUiTests',
                'Theme.ThemeChoiceUiTests'
            )
            Preview = @(
                'Preview.PreviewUiTests'
            )
        }
        foreach ($class in $cases[$Group]) {
            $label = ($class -split '\.')[-1]
            Invoke-RegressionCheck Desktop.Ui @($class) $label
        }
    }
}
if ($failed.Count) { throw "Check the results of $($failed -join ', ')." }
$global:LASTEXITCODE = 0
