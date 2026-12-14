#Requires -Version 7.0
# PowerShell 7 only: the runner uses .NET APIs that Windows PowerShell 5.1 does not have, so 5.1 is refused here at once
# rather than part-way through a run. The file still parses under 5.1.
[CmdletBinding(DefaultParameterSetName = 'start')]
param(
    [Parameter(Mandatory, ParameterSetName = 'start')]
    [Parameter(ParameterSetName = 'watch')]
    [Parameter(Mandatory, ParameterSetName = 'chat')]
    [Parameter(Mandatory, ParameterSetName = 'chat-file')]
    [string]$Workspace,

    [Parameter(Mandatory, ParameterSetName = 'start')]
    [string]$Goal,

    [Parameter(ParameterSetName = 'start')]
    [string[]]$Criterion = @(),

    [Parameter(ParameterSetName = 'start')]
    [ValidateNotNullOrEmpty()]
    [string[]]$HardRequirement = @(),

    [Parameter(ParameterSetName = 'start')]
    [ValidateNotNullOrEmpty()]
    [string[]]$Artifact = @(),

    [Parameter(ParameterSetName = 'start')]
    [ValidateRange(1, 65536)]
    [int]$ReasoningBudget = 8192,

    [string]$TuneVariant = '',

    [ValidateSet('ud-q4-xl', 'ista-iq3')]
    [string]$ModelProfile = 'ud-q4-xl',

    [ValidateNotNullOrEmpty()]
    [string]$NodeRuntimeProfile = 'stock',

    [Parameter(Mandatory, ParameterSetName = 'read')]
    [Parameter(Mandatory, ParameterSetName = 'watch')]
    [Parameter(Mandatory, ParameterSetName = 'pause')]
    [Parameter(Mandatory, ParameterSetName = 'resume')]
    [Parameter(Mandatory, ParameterSetName = 'continue')]
    [Parameter(Mandatory, ParameterSetName = 'stop')]
    # With -AcceptReview or -ReturnReview it is optional: left out, the one session whose goal waits for review is answered,
    # and none or several is refused.
    [Parameter(ParameterSetName = 'accept-review')]
    [Parameter(ParameterSetName = 'return-review')]
    [Parameter(Mandatory, ParameterSetName = 'send')]
    [Parameter(Mandatory, ParameterSetName = 'send-file')]
    [Parameter(Mandatory, ParameterSetName = 'plan-show')]
    [Parameter(Mandatory, ParameterSetName = 'plan-accept')]
    [Parameter(Mandatory, ParameterSetName = 'plan-reject')]
    [Parameter(Mandatory, ParameterSetName = 'say')]
    [string]$Session,

    [Parameter(ParameterSetName = 'read')]
    [Parameter(ParameterSetName = 'watch')]
    [ValidateRange(1, 20)]
    [int]$Turns = 3,

    [Parameter(ParameterSetName = 'start')]
    [switch]$NoLimit,

    # A rigorous goal (ag1s run --rigorous): it also pins the strength check and an independent review, and completes
    # only once its tests are shown to notice small changes of the code and no finding of the review stands. Off by
    # default; nothing else of the run changes.
    [Parameter(ParameterSetName = 'start')]
    [switch]$Rigorous,

    # Let a large goal be offered plan first (2026-12-11): without it the run passes 'ag1s run --no-plan-offer' when the
    # payload's ag1s knows it (asked of the client, DevClientOptions.ps1), so the goal starts as given and nobody is left to
    # answer a card; an older ag1s has no offer and starts it as it always did. With it, a large goal waits on the card until
    # it is answered with 'ag1s session send <session> --prompt "Plan first"' (or "Start now"); an older ag1s says so and goes on.
    [Parameter(ParameterSetName = 'start')]
    [switch]$PlanOffer,

    [Parameter(ParameterSetName = 'start')]
    [Parameter(ParameterSetName = 'chat')]
    [Parameter(ParameterSetName = 'chat-file')]
    [Parameter(ParameterSetName = 'send')]
    [Parameter(ParameterSetName = 'send-file')]
    [switch]$SkipModelStart,

    [Parameter(ParameterSetName = 'start')]
    [Parameter(ParameterSetName = 'chat')]
    [Parameter(ParameterSetName = 'chat-file')]
    [Parameter(ParameterSetName = 'send')]
    [Parameter(ParameterSetName = 'send-file')]
    [ValidateSet('llamacpp', 'strata')]
    [string]$ModelEngine = 'llamacpp',

    [Parameter(Mandatory, ParameterSetName = 'pause')]
    [switch]$Pause,

    [Parameter(Mandatory, ParameterSetName = 'resume')]
    [switch]$Resume,

    [Parameter(Mandatory, ParameterSetName = 'continue')]
    [switch]$ContinueGoal,

    # The owner's message to a goal (2026-12-11). With -Session alone: 'ag1s goal say <session> <text>', given to the goal the Host
    # carries on as the start of its next turn; it waits until that turn has started, and a goal nothing carries on refuses it and
    # says what gives it. With -Resume or -ContinueGoal: '--say <text>', the first turn of the resumed or continued goal.
    [Parameter(Mandatory, ParameterSetName = 'say')]
    [Parameter(ParameterSetName = 'resume')]
    [Parameter(ParameterSetName = 'continue')]
    [ValidateNotNullOrEmpty()]
    [string]$Say,

    [Parameter(Mandatory, ParameterSetName = 'stop')]
    [switch]$Stop,

    [Parameter(Mandatory, ParameterSetName = 'accept-review')]
    [switch]$AcceptReview,

    [Parameter(Mandatory, ParameterSetName = 'return-review')]
    [switch]$ReturnReview,

    [Parameter(Mandatory, ParameterSetName = 'read')]
    [switch]$Read,

    [Parameter(Mandatory, ParameterSetName = 'watch')]
    [switch]$Watch,

    [Parameter(Mandatory, ParameterSetName = 'maintenance')]
    [ValidateSet('begin', 'end', 'status')]
    [string]$Maintenance,

    [Parameter(ParameterSetName = 'watch')]
    [ValidateRange(1, 20)]
    [int]$IntervalSeconds = 5,

    [Parameter(ParameterSetName = 'watch')]
    [ValidateRange(0, 100000)]
    [int]$MaxPolls = 0,

    [Parameter(ParameterSetName = 'watch')]
    [switch]$Heartbeat,

    [Parameter(ParameterSetName = 'watch')]
    [ValidateRange(1, 65536)]
    [int]$ActionWarningTokens = 32768,

    # chat and send (2026-12-11): a plain session with no goal, and the owner's message into a session, each as the desktop's message
    # box sends it. -Prompt or -PromptFile, one of them; the -file sets are the same commands with the message read from a file.
    [Parameter(Mandatory, ParameterSetName = 'chat')]
    [Parameter(Mandatory, ParameterSetName = 'send')]
    [ValidateNotNullOrEmpty()]
    [string]$Prompt,

    [Parameter(Mandatory, ParameterSetName = 'chat-file')]
    [Parameter(Mandatory, ParameterSetName = 'send-file')]
    [ValidateNotNullOrEmpty()]
    [string]$PromptFile,

    [Parameter(Mandatory, ParameterSetName = 'status')]
    [switch]$Status,

    # The plan of a plan-first goal (2026-12-11), answered only on purpose: neither the client that follows the turn (-Send, or the
    # start) nor AG1S_DEV_HEADLESS_AUTO_APPROVE ever answers it; it waits, and the client that follows the turn says so. -PlanShow
    # writes the plan put to the owner, every step in full, and its digest ('ag1s plan show <session> --wait <s>'); -AcceptPlan and
    # -RejectPlan answer it with the start of that digest ('ag1s plan accept|reject <session> <digest>'), -RejectPlan with the
    # model told -Reason. Run them from another shell while the -Send or start that follows the turn waits.
    [Parameter(Mandatory, ParameterSetName = 'plan-show')]
    [switch]$PlanShow,

    [Parameter(ParameterSetName = 'plan-show')]
    [ValidateRange(0, 3600)]
    [int]$WaitSeconds = 0,

    [Parameter(Mandatory, ParameterSetName = 'plan-accept')]
    [switch]$AcceptPlan,

    [Parameter(Mandatory, ParameterSetName = 'plan-reject')]
    [switch]$RejectPlan,

    [Parameter(Mandatory, ParameterSetName = 'plan-accept')]
    [Parameter(Mandatory, ParameterSetName = 'plan-reject')]
    [ValidateNotNullOrEmpty()]
    [string]$Digest,

    [Parameter(ParameterSetName = 'plan-reject')]
    [string]$Reason = '',

    # Every session, one line each ('ag1s session list'); since 2026-12-11 the line also says what of it waits for the owner: a plan to
    # accept or reject (with the 'ag1s plan show' that reads it), an approval, the offer to plan first, or a decision card.
    [Parameter(ParameterSetName = 'list')]
    [switch]$List
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# This script belongs to AG1-dev. It never calls the installed AG1 Sharp client and it refuses a workspace
# outside the dev test root, so supervised tests cannot accidentally grant the production project.
$repo = Split-Path -Parent $PSScriptRoot
$payload = Join-Path $repo 'artifacts\install\payload'
$client = Join-Path $payload 'ag1s.exe'
$desktop = Join-Path $payload 'ag1s-desktop.exe'
$dataParent = (Join-Path $env:USERPROFILE 'Documents')
# Keep new contained Node/Vite workspaces off the user's Documents ancestry: native
# tools may enumerate parents while resolving a project root.  The shallow root is
# an AG1-dev-only, dedicated directory; the legacy Documents root stays allowlisted
# so existing captured runs remain readable and controllable, but it is not where
# new compatibility benchmarks should be created.
$workspaceRoots = @((Import-PowerShellDataFile -LiteralPath (Join-Path $PSScriptRoot 'DevWorkspaceRoots.psd1')).Roots)
if ($workspaceRoots.Count -eq 0) { throw "build\DevWorkspaceRoots.psd1 names no workspace root." }
$tuneDirectory = Join-Path $repo 'build\live\tune'
$nodeRuntimeProfilesFile = Join-Path $repo 'build\live\node-runtime-profiles.json'
$server = $null
$model = $null
$modelAlias = $null
$serverPort = 0

function Get-QwenTuneProfile {
    $tuneNames = @{
        'ud-q4-xl' = 'qwen4.json'
        'ista-iq3' = 'qwen4-ista-iq3.json'
    }
    $tuneFile = Join-Path $tuneDirectory $tuneNames[$ModelProfile]
    if (-not (Test-Path -LiteralPath $tuneFile -PathType Leaf)) { throw "Qwen tuning profile is missing: $tuneFile" }
    $profile = Get-Content -LiteralPath $tuneFile -Raw | ConvertFrom-Json
    $alias = if ($null -ne $profile.PSObject.Properties['alias']) { [string]$profile.alias } elseif ($ModelProfile -eq 'ud-q4-xl') { 'Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002' } else { '' }
    if ([string]::IsNullOrWhiteSpace($profile.runtime) -or [string]::IsNullOrWhiteSpace($profile.model) -or [string]::IsNullOrWhiteSpace($profile.mmproj) -or [string]::IsNullOrWhiteSpace($alias) -or $null -eq $profile.sampling) {
        throw "Qwen tuning profile is missing runtime, model, vision projector, alias, or sampling fields: $tuneFile"
    }
    $port = [int]$profile.port
    if ($port -lt 1024 -or $port -gt 65535) { throw "Qwen tuning profile has an invalid port: $tuneFile" }
    $effectiveTuneVariant = if ([string]::IsNullOrWhiteSpace($TuneVariant)) { [string]$profile.defaultVariant } else { $TuneVariant }
    if ([string]::IsNullOrWhiteSpace($effectiveTuneVariant)) {
        throw "Qwen tuning profile has no defaultVariant; pass -TuneVariant explicitly: $tuneFile"
    }
    $variant = @($profile.variants | Where-Object { $_.label -eq $effectiveTuneVariant })
    if ($variant.Count -ne 1) { throw "Qwen tuning variant '$effectiveTuneVariant' is not defined exactly once in $tuneFile" }
    $settings = [ordered]@{}
    $tokens = @($profile.base -split '\s+' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    for ($index = 0; $index -lt $tokens.Count; $index++) {
        if (-not $tokens[$index].StartsWith('--', [StringComparison]::Ordinal)) { throw "Invalid base option in ${tuneFile}: $($tokens[$index])" }
        $value = ''
        if ($index + 1 -lt $tokens.Count -and -not $tokens[$index + 1].StartsWith('--', [StringComparison]::Ordinal)) { $value = $tokens[++$index] }
        $nameIndex = if ($value.Length -gt 0) { $index - 1 } else { $index }
        $settings[$tokens[$nameIndex]] = $value
    }
    foreach ($property in $variant[0].set.PSObject.Properties) { $settings[$property.Name] = [string]$property.Value }
    $arguments = [System.Collections.Generic.List[string]]::new()
    foreach ($setting in $settings.GetEnumerator()) {
        $arguments.Add($setting.Key)
        if (-not [string]::IsNullOrEmpty($setting.Value)) { $arguments.Add($setting.Value) }
    }
    foreach ($samplingArgument in @('--temp', ([double]$profile.sampling.temperature).ToString([Globalization.CultureInfo]::InvariantCulture), '--top-p', ([double]$profile.sampling.top_p).ToString([Globalization.CultureInfo]::InvariantCulture), '--top-k', ([int]$profile.sampling.top_k).ToString([Globalization.CultureInfo]::InvariantCulture), '--min-p', ([double]$profile.sampling.min_p).ToString([Globalization.CultureInfo]::InvariantCulture))) {
        $arguments.Add([string]$samplingArgument)
    }
    return [pscustomobject]@{
        File = $tuneFile
        Variant = $effectiveTuneVariant
        Runtime = $profile.runtime
        Model = $profile.model
        Mmproj = [string]$profile.mmproj
        Alias = $alias
        Port = $port
        ExpectedArtifacts = $profile.expect
        RequiredCommandFragments = @($profile.requiredCommandFragments | ForEach-Object { [string]$_ })
        Arguments = $arguments.ToArray()
        Sampling = $profile.sampling
    }
}

function Assert-QwenTuneArtifacts {
    param([Parameter(Mandatory)]$Tune)

    if ($null -eq $Tune.ExpectedArtifacts) { throw "Qwen tuning profile has no expected-artifact manifest: $($Tune.File)" }
    foreach ($entry in $Tune.ExpectedArtifacts.PSObject.Properties) {
        $path = [string]$entry.Name
        $expected = @($entry.Value)
        if ($expected.Count -ne 2) { throw "Qwen tuning profile has an invalid artifact entry: $path" }
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Qwen tuning artifact is missing: $path" }
        $item = Get-Item -LiteralPath $path
        if ($item.Length -ne [int64]$expected[0]) { throw "Qwen tuning artifact has an unexpected byte count: $path" }
        $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash
        if (-not [string]::Equals($actual, [string]$expected[1], [StringComparison]::OrdinalIgnoreCase)) {
            throw "Qwen tuning artifact has an unexpected SHA-256: $path"
        }
    }
}

function Get-DevNodeRuntimeProfile {
    if (-not (Test-Path -LiteralPath $nodeRuntimeProfilesFile -PathType Leaf)) {
        throw "AG1-dev Node runtime profile manifest is missing: $nodeRuntimeProfilesFile"
    }

    $manifest = Get-Content -LiteralPath $nodeRuntimeProfilesFile -Raw | ConvertFrom-Json
    if ($manifest.schemaVersion -ne 1) {
        throw "Unsupported AG1-dev Node runtime profile manifest schema: $nodeRuntimeProfilesFile"
    }

    $matches = @($manifest.profiles | Where-Object { $_.label -eq $NodeRuntimeProfile })
    if ($matches.Count -ne 1) {
        throw "AG1-dev Node runtime profile '$NodeRuntimeProfile' is not defined exactly once: $nodeRuntimeProfilesFile"
    }

    $profile = $matches[0]
    $dataDirectory = [string]$profile.dataDirectory
    if ([string]::IsNullOrWhiteSpace($dataDirectory) -or [IO.Path]::GetFileName($dataDirectory) -ne $dataDirectory) {
        throw "AG1-dev Node runtime profile '$NodeRuntimeProfile' has an invalid data directory: $nodeRuntimeProfilesFile"
    }

    $relativeToolchain = [string]$profile.toolchainRelativePath
    if ([string]::IsNullOrWhiteSpace($relativeToolchain) -or [IO.Path]::IsPathRooted($relativeToolchain)) {
        throw "AG1-dev Node runtime profile '$NodeRuntimeProfile' has an invalid toolchain path: $nodeRuntimeProfilesFile"
    }

    $nodeDirectory = [IO.Path]::GetFullPath((Join-Path $repo $relativeToolchain))
    $repoRoot = [IO.Path]::GetFullPath($repo).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if (-not $nodeDirectory.StartsWith($repoRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw "AG1-dev Node runtime profile '$NodeRuntimeProfile' escapes the dev repository: $nodeRuntimeProfilesFile"
    }

    $bootstrapFromProgramFiles = [bool]$profile.bootstrapFromProgramFiles
    $expectedNodeVersion = if ($null -eq $profile.PSObject.Properties['expectedNodeVersion']) { '' } else { [string]$profile.expectedNodeVersion }
    $expectedUvVersion = if ($null -eq $profile.PSObject.Properties['expectedUvVersion']) { '' } else { [string]$profile.expectedUvVersion }
    $expectedNodeSha256 = if ($null -eq $profile.PSObject.Properties['expectedNodeSha256']) { '' } else { [string]$profile.expectedNodeSha256 }
    if (-not $bootstrapFromProgramFiles -and ([string]::IsNullOrWhiteSpace($expectedNodeVersion) -or [string]::IsNullOrWhiteSpace($expectedUvVersion) -or [string]::IsNullOrWhiteSpace($expectedNodeSha256))) {
        throw "AG1-dev Node runtime profile '$NodeRuntimeProfile' must declare its expected Node version, libuv version, and node.exe SHA-256: $nodeRuntimeProfilesFile"
    }

    return [pscustomobject]@{
        Label = [string]$profile.label
        Data = Join-Path $dataParent $dataDirectory
        NodeDirectory = $nodeDirectory
        BootstrapFromProgramFiles = $bootstrapFromProgramFiles
        ExpectedNodeVersion = $expectedNodeVersion
        ExpectedUvVersion = $expectedUvVersion
        ExpectedNodeSha256 = $expectedNodeSha256
    }
}

function Test-DevNodeRuntimeIdentity {
    param([Parameter(Mandatory)]$Runtime)

    if ([string]::IsNullOrWhiteSpace($Runtime.ExpectedNodeSha256)) {
        return
    }

    $node = Join-Path $Runtime.NodeDirectory 'node.exe'
    $actualHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $node).Hash
    if (-not [string]::Equals($actualHash, $Runtime.ExpectedNodeSha256, [StringComparison]::OrdinalIgnoreCase)) {
        throw "AG1-dev Node runtime '$($Runtime.Label)' has an unexpected node.exe SHA-256. Expected $($Runtime.ExpectedNodeSha256), got $actualHash."
    }

    $raw = & $node -p "JSON.stringify({node:process.version,uv:process.versions.uv})"
    if ($LASTEXITCODE -ne 0) {
        throw "AG1-dev Node runtime '$($Runtime.Label)' could not report its identity."
    }

    $identity = $raw | ConvertFrom-Json
    if (-not [string]::Equals([string]$identity.node, $Runtime.ExpectedNodeVersion, [StringComparison]::Ordinal) -or -not [string]::Equals([string]$identity.uv, $Runtime.ExpectedUvVersion, [StringComparison]::Ordinal)) {
        throw "AG1-dev Node runtime '$($Runtime.Label)' has an unexpected identity. Expected Node $($Runtime.ExpectedNodeVersion) / libuv $($Runtime.ExpectedUvVersion), got Node $($identity.node) / libuv $($identity.uv)."
    }
}

$tune = Get-QwenTuneProfile
$modelAlias = $tune.Alias
$serverPort = $tune.Port
$tuneArtifactsVerified = $false
$nodeRuntime = Get-DevNodeRuntimeProfile
$data = $nodeRuntime.Data
$supervisor = Join-Path $data 'supervisor'
$sharedSupervisor = Join-Path $dataParent 'AG1-dev-data\supervisor'
$maintenanceFile = Join-Path $sharedSupervisor 'payload-maintenance.lock'
$pidFile = Join-Path $sharedSupervisor 'qwen4-server.pid'
$serverLog = Join-Path $sharedSupervisor 'qwen4-server.log'
$serverErrorLog = Join-Path $sharedSupervisor 'qwen4-server.err.log'
$desktopPidFile = Join-Path $supervisor 'preview-desktop.pid'
$server = Join-Path $tune.Runtime 'llama-server.exe'
$model = $tune.Model

if (-not (Test-Path -LiteralPath $client)) { throw "AG1-dev payload is missing: $client" }
# Session journals and toolchain grants are profile-local. The Qwen server and payload replacement sentinel are
# intentionally shared: one GPU-bound localhost server cannot bind once per profile, and it is reused only after
# Test-QwenServerConfiguration verifies the recorded PID, executable, model, projector and reasoning budget.
$supervisorDirectories = @($data) + $workspaceRoots + @($supervisor, $sharedSupervisor)
New-Item -ItemType Directory -Path $supervisorDirectories -Force | Out-Null
$env:AG1S_DATA_DIR = $data
$env:AG1S_DEV_HEADLESS_OWNER = '1'
$env:AG1S_DEV_HEADLESS_AUTO_APPROVE = '1'

if ($Maintenance) {
    # A watcher uses the payload client on every poll, which intentionally wakes the isolated Host when it is absent.
    # Hold that poll loop at a durable, dev-only sentinel while a release package atomically replaces the payload.
    # This neither pauses a model turn nor changes the journal: package callers must stop a Host only after the watcher
    # acknowledges this sentinel, and clear it after the replacement is verified.
    switch ($Maintenance) {
        'begin' {
            Set-Content -LiteralPath $maintenanceFile -Value ("payload maintenance began " + (Get-Date -Format o)) -Encoding ascii
            Write-Output "AG1-dev payload maintenance is active: $maintenanceFile"
        }
        'end' {
            # Do not report the watcher as unblocked unless the sentinel is really gone.  A
            # suppressed ACL/filesystem failure here leaves a healthy-looking run permanently
            # unobserved, which is worse than surfacing an actionable packaging failure.
            Remove-Item -LiteralPath $maintenanceFile -Force -ErrorAction Stop
            if (Test-Path -LiteralPath $maintenanceFile) {
                throw "AG1-dev payload maintenance could not clear its sentinel: $maintenanceFile"
            }
            Write-Output "AG1-dev payload maintenance is inactive: $maintenanceFile"
        }
        'status' {
            if (Test-Path -LiteralPath $maintenanceFile) {
                Write-Output "AG1-dev payload maintenance is active: $maintenanceFile"
            }
            else {
                Write-Output "AG1-dev payload maintenance is inactive: $maintenanceFile"
            }
        }
    }
    exit
}

function Get-DevControlStatus {
    # Every command goes through the payload client with the dev data root in
    # its process environment. AG1 derives its pipe name from that root, so it
    # cannot address the installed production Host's pipe. Keep this explicit
    # and visible: a supervisor should never need to remember environment
    # variables or infer which copy of AG1 it contacted.
    [pscustomobject]@{
        Channel = 'AG1-dev supervised control'
        Client = $client
        DataDirectory = $data
        WorkspaceRoots = $workspaceRoots
        Payload = $payload
        TuneProfile = $tune.Variant
        TuneFile = $tune.File
        Model = $model
        VisionProjector = $tune.Mmproj
        PreviewDesktop = $desktop
        ReasoningBudget = $ReasoningBudget
        HardRequirementCount = $HardRequirement.Count
        ModelServerNow = Get-DevModelServerNow
    }
}

function Invoke-DevClient([string[]]$Arguments) {
    & $client @Arguments
    if ($LASTEXITCODE -ne 0) { throw "AG1-dev command failed ($LASTEXITCODE): ag1s $($Arguments -join ' ')" }
}

function Resolve-ReviewSession([string]$Named) {
    # The session a review answer is for. Named, it must be a session id. Left out, it is the one session whose goal waits
    # for the owner's review, read from 'ag1s session list --json'; none or several is refused, never guessed.
    if (-not [string]::IsNullOrWhiteSpace($Named)) {
        if ($Named -cnotmatch '^ses_[0-9a-f]{32}$') { throw "-Session '$Named' is not a session id (ses_ and 32 hex digits)." }
        return $Named
    }

    $listed = & $client 'session' 'list' '--json'
    if ($LASTEXITCODE -ne 0) { throw "AG1-dev command failed ($LASTEXITCODE): ag1s session list --json. Pass -Session to name the session." }
    $document = ($listed | Out-String) | ConvertFrom-Json
    if ($null -eq $document.PSObject.Properties['version'] -or $document.version -ne 1) {
        throw "ag1s session list --json did not answer with version 1 of its document; this payload may predate it. Pass -Session to name the session."
    }
    $waiting = @($document.sessions | Where-Object {
        ($_.run -eq 'reviewRequired') -or ($null -ne $_.PSObject.Properties['goal'] -and $_.goal.phase -eq 'reviewRequired')
    })
    if ($waiting.Count -eq 1) { return [string]$waiting[0].sessionId }
    if ($waiting.Count -eq 0) { throw 'No session has a goal that waits for review. Pass -Session to name one.' }
    throw "Several sessions have a goal that waits for review: $(@($waiting | ForEach-Object { $_.sessionId }) -join ', '). Pass -Session to name one."
}

function Grant-DevContainedRead([string]$Directory) {
    # icacls can report success without retaining an unresolved capability SID. Use the same ACL API as AG1's
    # own release gate so a repackaged dev payload is immediately runnable by its AppContainer tool host.
    if (-not (Test-Path -LiteralPath $Directory -PathType Container)) {
        throw "AG1-dev contained directory is missing: $Directory"
    }

    $sid = [System.Security.Principal.SecurityIdentifier]::new('S-1-15-3-1024-3937973246-4129219452-2262027994-3182244253-1884513501-1271796237-2919400485-3821424345')
    $info = [System.IO.DirectoryInfo]::new($Directory)
    $security = [System.IO.FileSystemAclExtensions]::GetAccessControl($info)
    $rights = [System.Security.AccessControl.FileSystemRights]::ReadAndExecute -bor [System.Security.AccessControl.FileSystemRights]::Synchronize
    $inheritance = [System.Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [System.Security.AccessControl.InheritanceFlags]::ObjectInherit
    $rule = [System.Security.AccessControl.FileSystemAccessRule]::new($sid, $rights, $inheritance, [System.Security.AccessControl.PropagationFlags]::None, [System.Security.AccessControl.AccessControlType]::Allow)
    $security.AddAccessRule($rule)
    [System.IO.FileSystemAclExtensions]::SetAccessControl($info, $security)
}

# Packaging replaces contained\, so establish the explicit capability entry before any command can wake the dev Host.
Grant-DevContainedRead (Join-Path $payload 'contained')

function Ensure-DevNodeToolchain {
    param([Parameter(Mandatory)]$Runtime)

    # A contained tool host intentionally inherits only granted toolchain directories. Keep a copy below AG1-dev
    # rather than changing Program Files ACLs: the runner needs npm, but production and the system install stay untouched.
    $systemNode = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFiles)) 'nodejs'
    $nodeDirectory = $Runtime.NodeDirectory
    if (-not (Test-Path -LiteralPath (Join-Path $nodeDirectory 'node.exe') -PathType Leaf)) {
        if (-not $Runtime.BootstrapFromProgramFiles) {
            throw "AG1-dev Node runtime '$($Runtime.Label)' is missing node.exe at $nodeDirectory; it will not silently fall back to the system or stock runtime."
        }
        if (-not (Test-Path -LiteralPath (Join-Path $systemNode 'node.exe') -PathType Leaf)) {
            throw "Node is required by this supervised build runner but was not found at $systemNode"
        }
        New-Item -ItemType Directory -Path $nodeDirectory -Force | Out-Null
        Get-ChildItem -LiteralPath $systemNode -Force | Copy-Item -Destination $nodeDirectory -Recurse -Force
    }

    Test-DevNodeRuntimeIdentity $Runtime
    Write-Output "AG1-dev Node runtime profile: $($Runtime.Label) ($nodeDirectory)"

    Grant-DevContainedRead $nodeDirectory

    $granted = & $client toolchain list
    if ($LASTEXITCODE -ne 0) { throw "AG1-dev command failed ($LASTEXITCODE): ag1s toolchain list" }
    if (-not (@($granted) -match [regex]::Escape($nodeDirectory))) {
        Invoke-DevClient @('toolchain', 'grant', $nodeDirectory)
    }
}

function Test-QwenServer {
    try {
        $models = Invoke-RestMethod -Uri "http://127.0.0.1:$serverPort/v1/models" -TimeoutSec 3
        $props = Invoke-RestMethod -Uri "http://127.0.0.1:$serverPort/props" -TimeoutSec 3
        return @($models.data | Where-Object { $_.id -eq $modelAlias }).Count -eq 1 -and $props.modalities.vision -eq $true
    }
    catch { return $false }
}

function Test-QwenServerConfiguration {
    # A reachable endpoint is insufficient: a stale local llama.cpp process can retain an old context,
    # sampling, or reasoning cap. Reuse only the exact process the dev supervisor recorded and whose
    # command line contains this run's selected model, projector, and reasoning budget.
    if (-not (Test-Path -LiteralPath $pidFile -PathType Leaf)) { return $false }
    $text = (Get-Content -LiteralPath $pidFile -Raw).Trim()
    $identifier = 0
    if (-not [int]::TryParse($text, [ref]$identifier)) { return $false }
    $process = Get-CimInstance Win32_Process -Filter "ProcessId=$identifier" -ErrorAction SilentlyContinue
    if ($null -eq $process -or -not [string]::Equals($process.ExecutablePath, $server, [StringComparison]::OrdinalIgnoreCase)) { return $false }
    $line = [string]$process.CommandLine
    if (-not ($line.Contains("--model $model", [StringComparison]::OrdinalIgnoreCase) `
        -and $line.Contains("--mmproj $($tune.Mmproj)", [StringComparison]::OrdinalIgnoreCase) `
        -and $line.Contains("--reasoning-budget $ReasoningBudget", [StringComparison]::OrdinalIgnoreCase))) {
        return $false
    }
    foreach ($fragment in $tune.RequiredCommandFragments) {
        if (-not $line.Contains($fragment, [StringComparison]::OrdinalIgnoreCase)) { return $false }
    }
    return $true
}

function Get-DevJsonMember($Object, [string]$Name) {
    if ($null -eq $Object) { return $null }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $null }
    return $property.Value
}

function Get-StrataHealth {
    # Strata answers llama.cpp's paths on the same port; only its /health names the service. llama.cpp's
    # /health has no `service` member, so this is $null for it, for a loading server and for no server.
    try {
        $health = Invoke-RestMethod -Uri "http://127.0.0.1:$serverPort/health" -TimeoutSec 3
        if ($null -eq $health -or $health -is [string]) { return $null }
        if (-not [string]::Equals([string](Get-DevJsonMember $health 'service'), 'strata', [StringComparison]::Ordinal)) { return $null }
        return $health
    }
    catch { return $null }
}

function Get-DevPortListener {
    $ids = @(Get-NetTCPConnection -State Listen -LocalPort $serverPort -ErrorAction SilentlyContinue | ForEach-Object { [int]$_.OwningProcess } | Sort-Object -Unique)
    $process = if ($ids.Count -eq 1) { Get-CimInstance Win32_Process -Filter "ProcessId=$($ids[0])" -ErrorAction SilentlyContinue } else { $null }
    return [pscustomobject]@{ Ids = $ids; Process = $process }
}

function Assert-StrataServer {
    # -ModelEngine strata uses an already running Strata; it starts and stops nothing. The profile and every
    # check below are shared with build\Start-DevStrata.ps1, which is the only script that starts or stops it.
    $strataFile = Join-Path $tuneDirectory 'qwen4-strata.json'
    if (-not (Test-Path -LiteralPath $strataFile -PathType Leaf)) { throw "Strata dev profile is missing: $strataFile. Restore it, then start Strata with build\Start-DevStrata.ps1." }
    $strata = Get-Content -LiteralPath $strataFile -Raw | ConvertFrom-Json
    $strataPort = 0
    if (-not [int]::TryParse([string](Get-DevJsonMember $strata 'port'), [ref]$strataPort) -or $strataPort -ne $serverPort) {
        throw "Strata dev profile's port ($(Get-DevJsonMember $strata 'port')) differs from the runner's port $serverPort in $($tune.File). Align them, then start Strata with build\Start-DevStrata.ps1."
    }
    $root = [string](Get-DevJsonMember $strata 'root')
    $family = [string](Get-DevJsonMember $strata 'family')
    $fragments = @(Get-DevJsonMember $strata 'requiredCommandFragments' | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) } | ForEach-Object { [string]$_ })
    if ([string]::IsNullOrWhiteSpace($root) -or [string]::IsNullOrWhiteSpace($family) -or $fragments.Count -eq 0) {
        throw "Strata dev profile lacks root, family or requiredCommandFragments: $strataFile. Fix it, then start Strata with build\Start-DevStrata.ps1."
    }
    $rootPrefix = [IO.Path]::GetFullPath($root).TrimEnd('\', '/') + '\'

    $listener = Get-DevPortListener
    $health = Get-StrataHealth
    if ($null -eq $health) {
        if ($listener.Ids.Count -eq 0) { throw "Nothing is listening on port $serverPort. Start Strata with build\Start-DevStrata.ps1." }
        $recorded = 0
        $isDevLlama = $null -ne $listener.Process `
            -and (Test-Path -LiteralPath $pidFile -PathType Leaf) `
            -and [int]::TryParse(([string](Get-Content -LiteralPath $pidFile -Raw)).Trim(), [ref]$recorded) `
            -and $recorded -eq [int]$listener.Process.ProcessId `
            -and [string]::Equals([string]$listener.Process.ExecutablePath, $server, [StringComparison]::OrdinalIgnoreCase)
        if ($isDevLlama) {
            throw "Port $serverPort is held by the AG1-dev llama-server (PID $recorded), not by Strata. Replace it with build\Start-DevStrata.ps1 -ReplaceLlamaServer."
        }
        $holder = if ($null -ne $listener.Process) { "$($listener.Process.Name) (PID $($listener.Process.ProcessId))" } else { "PID $($listener.Ids -join ', ')" }
        throw "Port $serverPort is held by $holder, which does not answer as Strata. Stop it yourself, then start Strata with build\Start-DevStrata.ps1."
    }
    if ((Get-DevJsonMember $health 'loaded') -ne $true) {
        throw "Strata on port $serverPort has not loaded its model (/health loaded is '$(Get-DevJsonMember $health 'loaded')'). Wait for it, or restart it with build\Start-DevStrata.ps1."
    }
    if (-not [string]::Equals([string](Get-DevJsonMember $health 'family'), $family, [StringComparison]::Ordinal)) {
        throw "Strata on port $serverPort serves family '$(Get-DevJsonMember $health 'family')', not '$family'. Restart it with build\Start-DevStrata.ps1."
    }
    if ((Get-DevJsonMember $health 'images') -ne $true) {
        throw "Strata on port $serverPort does not accept images (/health images is '$(Get-DevJsonMember $health 'images')'). Restart it with build\Start-DevStrata.ps1."
    }
    # The port is held by Strata's Python front server (serve.server under the root); the engine is its strata.exe
    # child under the root, listens on no port, and is the process that carries the model flags.
    $process = $listener.Process
    if ($null -eq $process) {
        throw "Strata answers on port $serverPort, but its listening process could not be identified (PID $($listener.Ids -join ', ')). Check it with build\Start-DevStrata.ps1 -Status."
    }
    $path = [string]$process.ExecutablePath
    $serverLine = [string]$process.CommandLine
    if (-not $path.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase) -or -not $serverLine.Contains('serve.server', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Port $serverPort answers as Strata, but its listening process $($process.Name) (PID $($process.ProcessId), $path) is not this install's Strata front server (serve.server under $rootPrefix). Stop it yourself, then start this install with build\Start-DevStrata.ps1."
    }
    $engines = @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($process.ProcessId)" -ErrorAction SilentlyContinue | Where-Object {
        [string]::Equals([string]$_.Name, 'strata.exe', [StringComparison]::OrdinalIgnoreCase) -and ([string]$_.ExecutablePath).StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)
    })
    if ($engines.Count -eq 0) {
        throw "The Strata front server (PID $($process.ProcessId)) on port $serverPort has no strata.exe engine child under $rootPrefix. Restart it with build\Start-DevStrata.ps1."
    }
    $engine = $engines[0]
    $line = [string]$engine.CommandLine
    $missing = @($fragments | Where-Object { -not [regex]::IsMatch($line, '(?<![^\s"])' + [regex]::Escape($_) + '(?![^\s"])', [Text.RegularExpressions.RegexOptions]::IgnoreCase) })
    if ($missing.Count -gt 0) {
        throw "The Strata engine (PID $($engine.ProcessId), front server PID $($process.ProcessId)) lacks required settings: $($missing -join ', '). Without the prompt-cache settings AG1 re-reads the whole conversation on every request. Restart it with build\Start-DevStrata.ps1."
    }
    Write-Output "Model server: Strata serving $(Get-DevJsonMember $health 'model') on port $serverPort (front server PID $($process.ProcessId), engine PID $($engine.ProcessId)); verified against $strataFile."
}

function Get-DevModelServerNow {
    # Read-only: it calls no start or stop path, so -Status stays safe while a run is active.
    $strataHealth = Get-StrataHealth
    if ($null -ne $strataHealth) { return "Strata serving $(Get-DevJsonMember $strataHealth 'model')" }
    if ((Test-QwenServer) -and (Test-QwenServerConfiguration)) { return 'llama.cpp (verified AG1-dev profile)' }
    if (@(Get-NetTCPConnection -State Listen -LocalPort $serverPort -ErrorAction SilentlyContinue).Count -gt 0) { return 'a server that is not the verified AG1-dev profile' }
    return "nothing is listening on port $serverPort"
}

function Get-DevPreviewDesktop {
    if (-not (Test-Path -LiteralPath $desktopPidFile -PathType Leaf)) { return $null }
    $raw = (Get-Content -LiteralPath $desktopPidFile -Raw).Trim()
    $identifier = 0
    if (-not [int]::TryParse($raw, [ref]$identifier)) { return $null }
    $candidate = Get-Process -Id $identifier -ErrorAction SilentlyContinue
    if ($null -eq $candidate -or $candidate.ProcessName -ne 'ag1s-desktop') { return $null }
    if (-not [string]::Equals($candidate.Path, $desktop, [StringComparison]::OrdinalIgnoreCase)) { return $null }
    return $candidate
}

function Start-DevPreviewDesktop {
    if (Get-DevPreviewDesktop) { return }
    if (-not (Test-Path -LiteralPath $desktop -PathType Leaf)) { throw "AG1-dev preview desktop is missing: $desktop" }

    # The desktop already owns AG1's native preview tool: its WebView2 pane serves
    # workspace files, can execute page scripts, and returns Page.captureScreenshot
    # images through the Host.  Keep this dev-only pane unseen but genuinely alive;
    # a supervised model must receive `preview`, not invent Chrome/CDP workarounds.
    $env:AG1S_DESKTOP_UNSEEN = '1'
    $started = Start-Process -FilePath $desktop -WindowStyle Hidden -PassThru
    Set-Content -LiteralPath $desktopPidFile -Value $started.Id -Encoding ascii
    # Process survival is only a quick launch sanity check. The readiness
    # contract is the Host-confirmed attachment below, so do not burn fifteen
    # seconds before we begin checking it.
    $deadline = (Get-Date).AddSeconds(2)
    do {
        Start-Sleep -Milliseconds 500
        if ($started.HasExited) { throw "AG1-dev preview desktop exited during startup ($($started.ExitCode))." }
    } while ((Get-Date) -lt $deadline)
}

function Wait-DevPreviewAttached {
    # A living desktop process is not proof that its WebView2 preview pane has
    # attached. Preview is offered only while a session is loaded with a pane
    # attached, so starting a goal in that gap permanently removes visual QA
    # from the model's tool catalog. Fail closed instead of letting the model
    # invent an untrusted CDP/browser workaround.
    $deadline = (Get-Date).AddSeconds(45)
    do {
        $status = @(& $client host status 2>&1)
        if ($LASTEXITCODE -eq 0 -and $status -match '^preview\s+attached$') {
            return
        }

        $preview = Get-DevPreviewDesktop
        if ($null -eq $preview) {
            Start-DevPreviewDesktop
        }

        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)

    throw 'AG1-dev preview desktop did not attach within 45 seconds. The supervised goal was not started because it would lack AG1''s native preview tool.'
}

function Get-QwenDecodeHeartbeat {
    # The session transcript is deliberately durable rather than streaming:
    # AG1 records a reasoning block only when that request settles.  When a
    # supervisor opts into -Heartbeat, expose a compact local-only signal that
    # the configured Qwen server is still decoding, without pretending it is a
    # transcript event or forwarding model text anywhere.
    try {
        # Assigned first: Invoke-RestMethod writes a JSON array as one object, so piping it would test the array, not its slots.
        $slots = Invoke-RestMethod -Uri "http://127.0.0.1:$serverPort/slots" -TimeoutSec 2
        $active = @(@($slots) | Where-Object { $_.is_processing })
        if ($active.Count -ne 1) { return $null }
        $slot = $active[0]
        # llama.cpp's slot has id_task and next_token; Strata's has only id and n_prompt_tokens.
        $taskId = Get-DevJsonMember $slot 'id_task'
        if ($null -eq $slot.PSObject.Properties['id_task']) { $taskId = Get-DevJsonMember $slot 'id' }
        if ($null -eq $slot.PSObject.Properties['next_token']) {
            $promptTokens = Get-DevJsonMember $slot 'n_prompt_tokens'
            return [pscustomobject]@{ TaskId = $taskId; Decoded = 0; Remaining = $null; Prompt = $(if ($null -ne $promptTokens) { [int]$promptTokens } else { $null }) }
        }
        $next = @($slot.next_token)[0]
        if ($null -eq $next) { return [pscustomobject]@{ TaskId = $taskId; Decoded = 0; Remaining = $null; Prompt = $null } }
        return [pscustomobject]@{ TaskId = $taskId; Decoded = [int]$next.n_decoded; Remaining = [int]$next.n_remain; Prompt = $null }
    }
    catch { return $null }
}

function Get-WorkspaceHeartbeat([string]$Directory) {
    if ([string]::IsNullOrWhiteSpace($Directory) -or -not (Test-Path -LiteralPath $Directory -PathType Container)) { return $null }
    $file = Get-ChildItem -LiteralPath $Directory -File -Recurse -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '\\(?:\.git|node_modules)\\' } |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First 1
    if ($null -eq $file) { return 'workspace has no files yet' }
    $relative = [IO.Path]::GetRelativePath($Directory, $file.FullName).Replace('\', '/')
    return "$relative changed $($file.LastWriteTimeUtc.ToString('o')) ($($file.Length) bytes)"
}

function Start-QwenServer {
    # Strata answers llama.cpp's paths but not this profile's alias; name it before hashing the model files.
    if ($null -ne (Get-StrataHealth)) {
        throw "Port $serverPort is served by Strata, not by the AG1-dev llama.cpp profile. Pass -ModelEngine strata to run against it, or stop it with build\Start-DevStrata.ps1 -Stop."
    }
    if (-not $script:tuneArtifactsVerified) {
        Assert-QwenTuneArtifacts $tune
        $script:tuneArtifactsVerified = $true
    }
    if (Test-QwenServer) {
        if (Test-QwenServerConfiguration) { return }
        throw "Port $serverPort is served by Qwen, but not by the exact AG1-dev profile (including reasoning budget $ReasoningBudget). Refusing to reuse or replace it automatically; verify the recorded dev PID/path, stop only that process, then retry."
    }
    if (Get-NetTCPConnection -State Listen -LocalPort $serverPort -ErrorAction SilentlyContinue) {
        throw "Port $serverPort is in use by a Qwen server that does not expose vision. Refusing to replace it; restart only the verified AG1-dev Qwen server with $($tune.Mmproj)."
    }
    if (-not (Test-Path -LiteralPath $server)) { throw "llama.cpp b12973 is missing: $server" }
    if (-not (Test-Path -LiteralPath $model)) { throw "Qwen 4 model is missing: $model" }
    if (-not (Test-Path -LiteralPath $tune.Mmproj)) { throw "Qwen 4 vision projector is missing: $($tune.Mmproj)" }

    $arguments = @(
        '--model', $model, '--mmproj', $tune.Mmproj, '--alias', $modelAlias, '--host', '127.0.0.1', '--port', "$serverPort", '--jinja', '--no-webui', '--parallel', '1'
    )
    $arguments += $tune.Arguments
    # Start-Process joins its ArgumentList before CreateProcess. Keep this multi-word
    # llama.cpp value quoted as one Windows argument: without the embedded quotes the
    # server consumes only "Thinking" and rejects the following "budget" token before
    # it can load Qwen. The numeric budget itself is a normal single-token argument.
    $budgetMessage = 'Thinking budget reached. Stop expanding alternatives. Select the smallest concrete tool action justified by verified evidence, execute it, and use its receipt before planning further.'
    $arguments += @(
        '--reasoning-budget', "$ReasoningBudget",
        '--reasoning-budget-message', ('"' + $budgetMessage + '"')
    )
    $started = Start-Process -FilePath $server -ArgumentList $arguments -WindowStyle Hidden -RedirectStandardOutput $serverLog -RedirectStandardError $serverErrorLog -PassThru
    Set-Content -LiteralPath $pidFile -Value $started.Id -Encoding ascii
    $deadline = (Get-Date).AddMinutes(5)
    do {
        Start-Sleep -Seconds 3
        if (Test-QwenServer) { return }
    } while ((Get-Date) -lt $deadline -and -not $started.HasExited)
    $tail = @($serverLog, $serverErrorLog | Where-Object { Test-Path -LiteralPath $_ } | ForEach-Object { Get-Content -LiteralPath $_ -Tail 30 }) -join [Environment]::NewLine
    if (-not $tail) { $tail = '(no server log)' }
    throw "Qwen 4 did not become ready. Last server log lines:`n$tail"
}

if ($Pause) { Invoke-DevClient @('goal', 'pause', $Session); exit }
$sayArgs = if ($Say) { @('--say', $Say) } else { @() }
if ($Resume) { Invoke-DevClient (@('goal', 'resume', $Session) + $sayArgs); exit }
if ($ContinueGoal) { Invoke-DevClient (@('goal', 'continue', $Session) + $sayArgs); exit }
if ($PSCmdlet.ParameterSetName -eq 'say') { Invoke-DevClient @('goal', 'say', $Session, $Say); exit }
if ($Stop) { Invoke-DevClient @('session', 'stop', $Session); exit }
if ($AcceptReview) { Invoke-DevClient @('goal', 'review', (Resolve-ReviewSession $Session), 'accept'); exit }
if ($ReturnReview) { Invoke-DevClient @('goal', 'review', (Resolve-ReviewSession $Session), 'return'); exit }
if ($Read) { Invoke-DevClient @('session', 'read', $Session, '--turns', "$Turns"); exit }
if ($PSCmdlet.ParameterSetName -in @('plan-show', 'plan-accept', 'plan-reject')) {
    # The supervisor answers a plan on purpose, as the owner (AG1S_DEV_HEADLESS_OWNER above, dev data directories only).
    . (Join-Path $PSScriptRoot 'DevClientOptions.ps1')
    $answer = switch ($PSCmdlet.ParameterSetName) { 'plan-show' { 'show' } 'plan-accept' { 'accept' } default { 'reject' } }
    Invoke-DevClient (Get-DevPlanAnswerArguments -Answer $answer -Session $Session -Digest $(if ($answer -eq 'show') { '' } else { $Digest }) -Reason $Reason -WaitSeconds $WaitSeconds)
    exit
}
if ($Watch) {
    # `session read` persists a reasoning block only after that model request
    # settles. Hashing its complete response gives a quiet, lossless watch
    # view: tool events appear as they commit, while an in-flight reasoning
    # request simply produces no duplicate output. -Heartbeat is opt-in for
    # supervised long-reasoning runs: it proves local decode is alive without
    # flooding the transcript with model reasoning.
    $lastHash = $null
    $lastHeartbeat = $null
    $lastActivity = $null
    $lastMaintenance = $null
    $warnedTask = $null
    $poll = 0
    do {
        $poll++
        if (Test-Path -LiteralPath $maintenanceFile -PathType Leaf) {
            $maintenanceMessage = "AG1-dev watcher is paused for payload maintenance: $maintenanceFile"
            if ($Heartbeat -and $maintenanceMessage -ne $lastMaintenance) {
                Write-Output "=== $maintenanceMessage ==="
            }
            $lastMaintenance = $maintenanceMessage
            if ($MaxPolls -gt 0 -and $poll -ge $MaxPolls) { break }
            Start-Sleep -Seconds $IntervalSeconds
            continue
        }
        if ($null -ne $lastMaintenance) {
            # ReleasePackage replaces contained\ atomically. Its ACL is intentionally not copied, so renew the
            # explicit dev capability grant before this first post-maintenance client poll can wake a new Host.
            Grant-DevContainedRead (Join-Path $payload 'contained')
        }
        $lastMaintenance = $null
        $snapshot = & $client 'session' 'read' $Session '--turns' "$Turns" 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0) { throw "AG1-dev command failed ($LASTEXITCODE): ag1s session read $Session" }
        $bytes = [Text.Encoding]::UTF8.GetBytes($snapshot)
        $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
        if ($hash -ne $lastHash) {
            if ($null -ne $lastHash) { Write-Output "`n=== AG1-dev transcript update $(Get-Date -Format o) ===" }
            Write-Output $snapshot.TrimEnd()
            $lastHash = $hash
        }
        if ($Heartbeat) {
            $decode = Get-QwenDecodeHeartbeat
            if ($null -ne $decode) {
                $description = if ($null -ne $decode.Remaining) { "Qwen request $($decode.TaskId) decoding: $($decode.Decoded) tokens generated, $($decode.Remaining) remaining" }
                    elseif ($null -eq $decode.Prompt) { "Qwen request $($decode.TaskId) is active" }
                    else { "Qwen request $($decode.TaskId) is active (prompt $($decode.Prompt) tokens)" }
                if ($description -ne $lastHeartbeat) {
                    Write-Output "=== AG1-dev $description ==="
                    $lastHeartbeat = $description
                }
                if ($decode.Decoded -ge $ActionWarningTokens -and $warnedTask -ne $decode.TaskId) {
                    Write-Output "=== AG1-dev action-governor warning: $($decode.Decoded) tokens have decoded without a settled response or tool event. This supervisor cannot safely interrupt the in-flight provider request; the next automatic goal turn receives an explicit action nudge. ==="
                    $warnedTask = $decode.TaskId
                }
            }
            else {
                # Idle: forget the last line so the next busy period is reported even if it reads the same.
                $lastHeartbeat = $null
            }
            $activity = Get-WorkspaceHeartbeat $Workspace
            if ($null -ne $activity -and $activity -ne $lastActivity) {
                Write-Output "=== AG1-dev workspace evidence: $activity ==="
                $lastActivity = $activity
            }
        }
        if ($MaxPolls -gt 0 -and $poll -ge $MaxPolls) { break }
        Start-Sleep -Seconds $IntervalSeconds
    } while ($true)
    exit
}
if ($Status) {
    Get-DevControlStatus | Format-List | Out-String | Write-Output
    Invoke-DevClient @('session', 'list')
    exit
}
if ($List) { Invoke-DevClient @('session', 'list'); exit }

# --- chat and send (2026-12-11) ---------------------------------------------------------------------------------------------
# The same identity and environment as a goal's start: the dev data directory and owner opt-in set above, the model server
# checked or started as -ModelEngine says (unless -SkipModelStart), the Node runtime profile granted, and the unseen preview
# desktop attached. chat opens a plain session with no goal in a workspace below the dev roots and prints its session id; send
# gives the owner's message to a session with 'ag1s session send', which refuses a session with a turn running or an active
# goal, and prints the turn when it ends, with the decision card's replies under it when it made one.
if ($PSCmdlet.ParameterSetName -in @('chat', 'chat-file', 'send', 'send-file')) {
    $message = @()
    if ($PSBoundParameters.ContainsKey('PromptFile')) {
        $resolvedPromptFile = [IO.Path]::GetFullPath($PromptFile)
        if (-not (Test-Path -LiteralPath $resolvedPromptFile -PathType Leaf)) { throw "-PromptFile names no file: $resolvedPromptFile" }
        $message = @('--prompt-file', $resolvedPromptFile)
    }
    else {
        $message = @('--prompt', $Prompt)
    }

    if ($PSCmdlet.ParameterSetName -in @('send', 'send-file')) {
        if ($Session -cnotmatch '^ses_[0-9a-f]{32}$') { throw "-Session '$Session' is not a session id (ses_ and 32 hex digits)." }
    }
    else {
        $chatWorkspace = [IO.Path]::GetFullPath($Workspace)
        $chatRoot = $workspaceRoots | Where-Object {
            $chatWorkspace.StartsWith([IO.Path]::GetFullPath($_).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
        } | Select-Object -First 1
        if ($null -eq $chatRoot) { throw "The supervised runner only grants workspaces below one of: $($workspaceRoots -join ', ')" }
        if (-not (Test-Path -LiteralPath $chatWorkspace -PathType Container)) {
            New-Item -ItemType Directory -Path $chatWorkspace -Force | Out-Null
            Write-Output "Created AG1-dev supervised workspace: $chatWorkspace"
        }
    }

    if (-not $SkipModelStart) {
        if ($ModelEngine -eq 'strata') { Assert-StrataServer }
        else { Start-QwenServer }
    }
    Ensure-DevNodeToolchain $nodeRuntime
    Start-DevPreviewDesktop
    Wait-DevPreviewAttached

    if ($PSCmdlet.ParameterSetName -in @('send', 'send-file')) {
        Invoke-DevClient (@('session', 'send', $Session) + $message)
        exit
    }

    $listedWorkspaces = & $client workspace list
    if ($LASTEXITCODE -ne 0) { throw "AG1-dev command failed ($LASTEXITCODE): ag1s workspace list" }
    if (-not (@($listedWorkspaces) -match [regex]::Escape($chatWorkspace))) {
        Invoke-DevClient @('workspace', 'grant', $chatWorkspace)
    }
    # 'run --detach' leaves the session open after its first turn; its first line is 'started  <session>' or 'ended  <session>'.
    $said = @(& $client (@('run', '--workspace', $chatWorkspace, '--access', 'full-access') + $message + @('--detach')))
    if ($LASTEXITCODE -ne 0) { throw "AG1-dev command failed ($LASTEXITCODE): ag1s run --workspace $chatWorkspace --detach" }
    $said | Write-Output
    $opened = @($said | Select-String -Pattern '^(started|ended)  (ses_[0-9a-f]{32})$' | Select-Object -First 1)
    if ($opened.Count -eq 0) { throw 'ag1s run --detach did not name the session it opened.' }
    $chatSession = $opened[0].Matches[0].Groups[2].Value
    Write-Output "AG1-dev chat session: $chatSession"
    Write-Output "Next message: build\Invoke-DevSupervisedRun.ps1 -Session $chatSession -Prompt <text>"
    exit
}
# --- end of chat and send ---------------------------------------------------------------------------------------------------

if ($NoLimit -and ($HardRequirement.Count -eq 0 -or $Artifact.Count -eq 0)) {
    throw 'An unlimited autonomous AG1-dev goal requires at least one -HardRequirement and one declared -Artifact root. This keeps named delivery requirements durable and gives the supervisor a concrete preflight target.'
}

$resolvedWorkspace = [IO.Path]::GetFullPath($Workspace)
$allowedRoot = $null
foreach ($candidate in $workspaceRoots) {
    $resolvedRoot = [IO.Path]::GetFullPath($candidate).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if ($resolvedWorkspace.StartsWith($resolvedRoot, [StringComparison]::OrdinalIgnoreCase)) {
        $allowedRoot = $candidate
        break
    }
}
if ($null -eq $allowedRoot) {
    throw "The supervised runner only grants workspaces below one of: $($workspaceRoots -join ', ')"
}
# A new supervised benchmark should be one command, not a failed model launch followed by a
# hand-created empty folder and a fragile -SkipModelStart recovery.  The containment check above
# has already restricted this exact path to an AG1-dev-only root before any directory is created.
if (-not (Test-Path -LiteralPath $resolvedWorkspace -PathType Container)) {
    New-Item -ItemType Directory -Path $resolvedWorkspace -Force | Out-Null
    Write-Output "Created AG1-dev supervised workspace: $resolvedWorkspace"
}
if (-not $SkipModelStart) {
    if ($ModelEngine -eq 'strata') { Assert-StrataServer }
    else { Start-QwenServer }
}
# Establish the isolated Host from this runner first.  It inherits the AG1-dev
# owner opt-in, whereas a desktop-led cold start intentionally does not.  The
# hidden native Preview pane can then attach to that already-isolated Host.
Ensure-DevNodeToolchain $nodeRuntime
Start-DevPreviewDesktop
Wait-DevPreviewAttached
$listedWorkspaces = & $client workspace list
if ($LASTEXITCODE -ne 0) { throw "AG1-dev command failed ($LASTEXITCODE): ag1s workspace list" }
if (-not (@($listedWorkspaces) -match [regex]::Escape($resolvedWorkspace))) {
    Invoke-DevClient @('workspace', 'grant', $resolvedWorkspace)
}
$run = @('run', '--workspace', $resolvedWorkspace, '--access', 'full-access', '--goal', $Goal, '--detach')
foreach ($one in $Criterion) { $run += @('--criterion', $one) }
if ($HardRequirement.Count -gt 0) {
    $run += @('--criterion', 'NON-NEGOTIABLE DELIVERY CONTRACT: retain every requirement below on every continuation. A fallback, self-authored substitute, or honest limitation does not satisfy a named source, engine, dataset, integration, or verification requirement. If a requirement cannot be met after its evidenced attempt chain, state it as an unmet blocker; do not silently redefine it.')
    foreach ($one in $HardRequirement) { $run += @('--criterion', "NON-NEGOTIABLE REQUIREMENT: $one") }
}
if ($Artifact.Count -gt 0) {
    $roots = $Artifact -join ', '
    $run += @('--criterion', "Delivery contract: before completion, create the required roots ($roots) and make every local HTML, CSS, and ES-module reference from those roots resolve. The supervisor will run build/Test-DevArtifactContract.ps1 before review.")
}
if ($NoLimit) { $run += '--no-limit' }
if ($Rigorous) { $run += '--rigorous' }
. (Join-Path $PSScriptRoot 'DevClientOptions.ps1')
$offer = Get-DevPlanOfferArguments -Client $client -PlanOffer:$PlanOffer
if ($offer.Note) { Write-Host $offer.Note }
$run += $offer.Arguments
Invoke-DevClient $run
Invoke-DevClient @('session', 'list')
