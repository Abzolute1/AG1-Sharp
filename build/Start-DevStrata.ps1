[CmdletBinding(DefaultParameterSetName = 'start')]
param(
    [Parameter(Mandatory, ParameterSetName = 'stop')]
    [switch]$Stop,

    [Parameter(Mandatory, ParameterSetName = 'status')]
    [switch]$Status,

    [Parameter(ParameterSetName = 'start')]
    [switch]$ReplaceLlamaServer,

    [string]$TuneFile = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# This script belongs to AG1-dev. It starts, verifies, reports and stops the isolated Strata install
# (build\live\tune\qwen4-strata.json, by default %USERPROFILE%\Documents\strata-bench) as the dev model server on
# the port build\Invoke-DevSupervisedRun.ps1 uses, so a supervised goal can run with -ModelEngine strata. It runs
# under Windows PowerShell 5.1 and PowerShell 7.
#
# How one Strata server runs: the TCP port is held by a Python front server (python.exe under ROOT\terminal\, its
# command line contains "serve.server"); its children are the engine (strata.exe under ROOT\components\, which
# carries the model flags and listens on no port) and the image helper (strata-vision.exe, also under
# ROOT\components\). Both children hold graphics memory. The front server's parent is a supervisor (python.exe under
# ROOT\terminal\ running strata_control.runtime) that stays after the launcher exits and may restart the front
# server, so it counts as part of the serving stack and is stopped first. The launcher (python.exe running strata.py launch / tune)
# keeps part of its launch state per Windows session context, so process paths, not the launcher's memory, are
# the identity this script relies on.
#
# It stops only processes it can identify: the processes of this install that hold the model (every process whose
# executable lies under the profile's root and is strata.exe, strata-vision.exe, a python.exe whose command line
# contains serve.server, or a process whose command line contains strata_control.runtime), and, only with -ReplaceLlamaServer, the AG1-dev llama-server identified exactly as the
# runner's Test-QwenServerConfiguration does it (the PID recorded in AG1-dev-data\supervisor\qwen4-server.pid whose
# executable is qwen4.json's runtime\llama-server.exe). It never stops a launcher process (strata.py), refuses every
# change while a Strata tune is running, refuses to stop a server while a slot is processing a request, and never
# stops any other process on the port.
#
# The four --set prompt-cache settings in the profile's launch line are required, not tuning: AG1 rewrites its
# live state at the end of each request and Strata resumes only from its prompt-cache checkpoints (by default one
# per 16,384 tokens), so without dense checkpoints AG1 re-reads the whole conversation on every request. The
# profile's requiredCommandFragments are checked on the engine's real command line for that reason.
#
# The profile is plain JSON with no comments (ConvertFrom-Json in Windows PowerShell 5.1 rejects them). Members:
# engine ("strata"), root (the isolated install), feed (STRATA_UPDATE_FEED), port, model (the id /v1/models lists),
# family (/health's family), modelPath (the folder handed to --model-path), launch (launcher arguments without
# --model-path, --port, --yes, --no-tui and --restart, which this script adds), requiredCommandFragments.
#
#   build\Start-DevStrata.ps1                       start, or confirm it is already serving
#   build\Start-DevStrata.ps1 -ReplaceLlamaServer   stop the idle AG1-dev llama-server first, then start
#   build\Start-DevStrata.ps1 -Status               who holds the port; changes nothing
#   build\Start-DevStrata.ps1 -Stop                 stop this install's server, engine and image helper

if ([string]::IsNullOrWhiteSpace($TuneFile)) { $TuneFile = Join-Path $PSScriptRoot 'live\tune\qwen4-strata.json' }
$llamaTuneFile = Join-Path $PSScriptRoot 'live\tune\qwen4.json'
$llamaPidFile = (Join-Path $env:USERPROFILE 'Documents\AG1-dev-data\supervisor\qwen4-server.pid')
$addedLaunchOptions = @('--model-path', '--port', '--yes', '--no-tui', '--restart')
$summaryFlags = @('--draft', '--spec', '--prompt-cache-every', '--prompt-cache', '--prompt-cache-spread', '--prompt-cache-tail')

function Get-JsonMember {
    param($Object, [string]$Name)
    if ($null -eq $Object) { return $null }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $null }
    return $property.Value
}

function Test-Text {
    param([string]$Text, [string]$Part)
    if ([string]::IsNullOrEmpty($Text)) { return $false }
    return $Text.IndexOf($Part, [StringComparison]::OrdinalIgnoreCase) -ge 0
}

function Get-StrataProfile {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Strata dev profile is missing: $Path" }
    $raw = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    foreach ($name in @('engine', 'root', 'feed', 'model', 'family', 'modelPath', 'launch')) {
        if ([string]::IsNullOrWhiteSpace([string](Get-JsonMember $raw $name))) { throw "Strata dev profile has no '$name': $Path" }
    }
    if ([string](Get-JsonMember $raw 'engine') -ne 'strata') { throw "Strata dev profile's engine is not 'strata': $Path" }

    $root = [IO.Path]::GetFullPath([string](Get-JsonMember $raw 'root')).TrimEnd('\', '/')
    if (-not (Test-Path -LiteralPath $root -PathType Container)) { throw "Strata install folder is missing: $root" }
    $launcher = Join-Path $root 'terminal\current\bin\strata.cmd'
    if (-not (Test-Path -LiteralPath $launcher -PathType Leaf)) { throw "Strata launcher is missing: $launcher" }
    $modelPath = [string](Get-JsonMember $raw 'modelPath')
    if (-not (Test-Path -LiteralPath $modelPath)) { throw "Strata model path is missing: $modelPath" }

    $port = 0
    if (-not [int]::TryParse([string](Get-JsonMember $raw 'port'), [ref]$port) -or $port -lt 1024 -or $port -gt 65535) {
        throw "Strata dev profile has an invalid port: $Path"
    }

    $fragments = @(Get-JsonMember $raw 'requiredCommandFragments' | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ })
    if ($fragments.Count -eq 0) { throw "Strata dev profile has no requiredCommandFragments: $Path" }
    foreach ($fragment in $fragments) {
        if ([string]::IsNullOrWhiteSpace($fragment)) { throw "Strata dev profile has an empty required command fragment: $Path" }
    }

    $launch = @(([string](Get-JsonMember $raw 'launch')) -split '\s+' | Where-Object { $_ -ne '' })
    foreach ($token in $launch) {
        if ($addedLaunchOptions -contains $token) { throw "Strata dev profile's launch must not contain $token (this script adds it): $Path" }
    }

    return [pscustomobject]@{
        File = $Path
        Root = $root
        RootPrefix = $root + '\'
        Launcher = $launcher
        Feed = [string](Get-JsonMember $raw 'feed')
        Port = $port
        Model = [string](Get-JsonMember $raw 'model')
        Family = [string](Get-JsonMember $raw 'family')
        ModelPath = $modelPath
        Launch = $launch
        Fragments = $fragments
    }
}

function ConvertTo-ProcessInfo {
    param($Process)
    return [pscustomobject]@{
        ProcessId = [int]$Process.ProcessId
        ParentProcessId = [int]$Process.ParentProcessId
        Name = [string]$Process.Name
        Path = [string]$Process.ExecutablePath
        CommandLine = [string]$Process.CommandLine
    }
}

function Get-ProcessInfo {
    param([int]$Id)
    $process = Get-CimInstance Win32_Process -Filter "ProcessId=$Id" -ErrorAction SilentlyContinue
    if ($null -eq $process) { return [pscustomobject]@{ ProcessId = $Id; ParentProcessId = 0; Name = '(exited)'; Path = ''; CommandLine = '' } }
    return ConvertTo-ProcessInfo $process
}

function Get-PortOwner {
    param([int]$Port)
    $connections = @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue)
    if ($connections.Count -eq 0) { return $null }
    $ids = @($connections | ForEach-Object { [int]$_.OwningProcess } | Sort-Object -Unique)
    if ($ids.Count -ne 1) { throw "Port $Port is held by more than one process (PIDs $($ids -join ', ')). Refusing to act; inspect them yourself." }
    return Get-ProcessInfo $ids[0]
}

function Get-ListeningPorts {
    param([int]$ProcessId)
    return @(Get-NetTCPConnection -State Listen -OwningProcess $ProcessId -ErrorAction SilentlyContinue | ForEach-Object { [int]$_.LocalPort } | Sort-Object -Unique)
}

function Test-PortFree {
    param([int]$Port)
    return @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue).Count -eq 0
}

function Wait-PortFree {
    param([int]$Port, [int]$Seconds)
    $deadline = (Get-Date).AddSeconds($Seconds)
    while (-not (Test-PortFree $Port)) {
        if ((Get-Date) -ge $deadline) { return $false }
        Start-Sleep -Milliseconds 500
    }
    return $true
}

function Wait-ProcessesGone {
    param([int[]]$Ids, [int]$Seconds)
    if ($null -eq $Ids -or $Ids.Count -eq 0) { return $true }
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        $alive = @($Ids | Where-Object { $null -ne (Get-Process -Id $_ -ErrorAction SilentlyContinue) })
        if ($alive.Count -eq 0) { return $true }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)
    return $false
}

function Test-UnderRoot {
    param($Info, $Strata)
    if ($null -eq $Info -or [string]::IsNullOrEmpty($Info.Path)) { return $false }
    return $Info.Path.StartsWith($Strata.RootPrefix, [StringComparison]::OrdinalIgnoreCase)
}

function Get-ProcessKind {
    # The supervisor (strata_control.runtime) is part of the serving stack and is never a launcher. After it, the
    # launcher is tested first so that a strata.py process is never classified as something this script may stop.
    param($Info, $Strata)
    if (-not (Test-UnderRoot $Info $Strata)) { return 'foreign' }
    if (Test-Text $Info.CommandLine 'strata_control.runtime') { return 'supervisor' }
    if (Test-Text $Info.CommandLine 'strata.py') { return 'launcher' }
    if ($Info.Name -ieq 'strata.exe') { return 'engine' }
    if ($Info.Name -ieq 'strata-vision.exe') { return 'vision' }
    if ($Info.Name -ieq 'python.exe' -and (Test-Text $Info.CommandLine 'serve.server')) { return 'server' }
    return 'other'
}

function Get-KindLabel {
    param([string]$Kind)
    switch ($Kind) {
        'supervisor' { return 'Strata supervisor' }
        'server' { return 'Strata front server' }
        'engine' { return 'Strata engine' }
        'vision' { return 'Strata image helper' }
        default { return "Strata $Kind process" }
    }
}

function Get-InstallProcesses {
    param($Strata)
    $list = @()
    foreach ($process in @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue)) {
        $info = ConvertTo-ProcessInfo $process
        if (Test-UnderRoot $info $Strata) { $list += $info }
    }
    return $list
}

function Get-ModelHolders {
    param($Strata)
    return @(Get-InstallProcesses $Strata | Where-Object { @('supervisor', 'server', 'engine', 'vision') -contains (Get-ProcessKind $_ $Strata) })
}

function Get-StrataTunes {
    param($Strata)
    return @(Get-InstallProcesses $Strata | Where-Object { (Test-Text $_.CommandLine 'strata.py') -and (Test-Text $_.CommandLine ' tune ') })
}

function Assert-NoTune {
    param($Strata)
    $tunes = @(Get-StrataTunes $Strata)
    if ($tunes.Count -gt 0) {
        throw "A Strata tune is running (PID $(@($tunes | ForEach-Object { $_.ProcessId }) -join ', ')). Wait for it to finish or end it yourself, then retry; this script does not touch it."
    }
}

function Get-ServingStack {
    # This install holds the port when the listener is a serve.server process under the root. Its engine is the
    # strata.exe child under the root; Engine is $null when the front server has none (loading, or crashed).
    param($Owner, $Strata)
    if ($null -eq $Owner -or -not (Test-UnderRoot $Owner $Strata)) { return $null }
    if (-not (Test-Text $Owner.CommandLine 'serve.server') -or (Test-Text $Owner.CommandLine 'strata.py')) { return $null }
    $engines = @(Get-InstallProcesses $Strata | Where-Object { $_.ParentProcessId -eq $Owner.ProcessId -and $_.Name -ieq 'strata.exe' })
    $engine = $null
    if ($engines.Count -gt 0) { $engine = $engines[0] }
    return [pscustomobject]@{ Server = $Owner; Engine = $engine; EngineCount = $engines.Count }
}

function Get-Strays {
    # A stray holds the model outside the serving stack: neither the listener, nor a child of it (or of its engine),
    # nor the supervisor that is the listener's parent.
    param($Strata, $Stack)
    $serverId = -1
    $engineId = -1
    $parentId = -1
    if ($null -ne $Stack) {
        $serverId = $Stack.Server.ProcessId
        $parentId = $Stack.Server.ParentProcessId
        if ($null -ne $Stack.Engine) { $engineId = $Stack.Engine.ProcessId }
    }
    return @(Get-ModelHolders $Strata | Where-Object {
        $_.ProcessId -ne $serverId -and $_.ParentProcessId -ne $serverId -and $_.ParentProcessId -ne $engineId `
            -and -not ($_.ProcessId -eq $parentId -and (Get-ProcessKind $_ $Strata) -eq 'supervisor')
    })
}

function Get-DevLlamaServerPath {
    if (-not (Test-Path -LiteralPath $llamaTuneFile -PathType Leaf)) { return $null }
    try { $tune = Get-Content -LiteralPath $llamaTuneFile -Raw | ConvertFrom-Json }
    catch { return $null }
    $runtime = [string](Get-JsonMember $tune 'runtime')
    if ([string]::IsNullOrWhiteSpace($runtime)) { return $null }
    return Join-Path $runtime 'llama-server.exe'
}

function Test-DevLlamaServer {
    param($Info)
    if ($null -eq $Info) { return $false }
    $expected = Get-DevLlamaServerPath
    if ($null -eq $expected) { return $false }
    if (-not (Test-Path -LiteralPath $llamaPidFile -PathType Leaf)) { return $false }
    $text = ([string](Get-Content -LiteralPath $llamaPidFile -Raw)).Trim()
    $identifier = 0
    if (-not [int]::TryParse($text, [ref]$identifier)) { return $false }
    if ($identifier -ne $Info.ProcessId) { return $false }
    return [string]::Equals($Info.Path, $expected, [StringComparison]::OrdinalIgnoreCase)
}

function Get-ServerHealth {
    param([int]$Port)
    try {
        $response = Invoke-RestMethod -Uri "http://127.0.0.1:$Port/health" -TimeoutSec 3 -UseBasicParsing
        if ($null -eq $response -or $response -is [string]) { return $null }
        return $response
    }
    catch { return $null }
}

function Get-ServerSlots {
    # Assigned to a variable first: Windows PowerShell 5.1 writes a JSON array as one object.
    param([int]$Port)
    try {
        $response = Invoke-RestMethod -Uri "http://127.0.0.1:$Port/slots" -TimeoutSec 3 -UseBasicParsing
        if ($null -eq $response -or $response -is [string]) { return $null }
        return $response
    }
    catch { return $null }
}

function Test-ServerBusy {
    # Busy only when /slots answers and a slot says is_processing; a server whose /slots does not answer is not busy.
    param([int]$Port)
    foreach ($slot in @(Get-ServerSlots $Port)) {
        if ((Get-JsonMember $slot 'is_processing') -eq $true) { return $true }
    }
    return $false
}

function Assert-ServerIdle {
    # /slots is asked on every port the front server listens on. An engine without a listening front server is idle.
    param($Server)
    foreach ($port in @(Get-ListeningPorts $Server.ProcessId)) {
        if (Test-ServerBusy $port) {
            throw "Strata front server PID $($Server.ProcessId) on port $port is processing a request. Stop the AG1-dev session that uses it (build\Invoke-DevSupervisedRun.ps1 -Stop -Session <id>) or wait until it is idle, then retry."
        }
    }
}

function Assert-HoldersIdle {
    param($Strata, [object[]]$Holders)
    foreach ($holder in @($Holders | Where-Object { $null -ne $_ -and (Get-ProcessKind $_ $Strata) -eq 'server' })) { Assert-ServerIdle $holder }
}

function Get-MissingFragments {
    # A fragment must stand as whole tokens: '--prompt-cache 12' does not match '--prompt-cache 120'.
    param([string]$CommandLine, [string[]]$Fragments)
    $missing = @()
    foreach ($fragment in $Fragments) {
        $pattern = '(?<![^\s"])' + [regex]::Escape($fragment) + '(?![^\s"])'
        if (-not [regex]::IsMatch($CommandLine, $pattern, [Text.RegularExpressions.RegexOptions]::IgnoreCase)) { $missing += $fragment }
    }
    return $missing
}

function Get-EngineFlagSummary {
    # Each flag with its value as found on the engine's command line (a flag followed by another flag has no value).
    param([string]$CommandLine)
    $tokens = @([regex]::Matches($CommandLine, '"[^"]*"|\S+') | ForEach-Object { $_.Value.Trim('"') })
    $parts = @()
    foreach ($flag in $summaryFlags) {
        $index = -1
        for ($i = 0; $i -lt $tokens.Count; $i++) { if ($tokens[$i] -ieq $flag) { $index = $i; break } }
        if ($index -lt 0) { $parts += "$flag (absent)" }
        elseif ($index + 1 -lt $tokens.Count -and -not $tokens[$index + 1].StartsWith('--', [StringComparison]::Ordinal)) { $parts += "$flag $($tokens[$index + 1])" }
        else { $parts += $flag }
    }
    return ($parts -join ' ')
}

function Get-HealthProblems {
    param($Health, $Strata)
    if ($null -eq $Health) { return @("GET /health on port $($Strata.Port) did not answer") }
    $problems = @()
    if ([string](Get-JsonMember $Health 'service') -ne 'strata') { $problems += "/health service is '$(Get-JsonMember $Health 'service')', not 'strata'" }
    if ((Get-JsonMember $Health 'loaded') -ne $true) { $problems += "/health loaded is '$(Get-JsonMember $Health 'loaded')', not true" }
    if ([string](Get-JsonMember $Health 'family') -ne $Strata.Family) { $problems += "/health family is '$(Get-JsonMember $Health 'family')', not '$($Strata.Family)'" }
    if ((Get-JsonMember $Health 'images') -ne $true) { $problems += "/health images is '$(Get-JsonMember $Health 'images')', not true" }
    return $problems
}

function Get-StackProblems {
    # Everything that keeps the serving stack from being the AG1-dev profile: /health, the engine child, its flags.
    param($Stack, $Strata)
    $problems = @(Get-HealthProblems (Get-ServerHealth $Strata.Port) $Strata)
    if ($null -eq $Stack.Engine) {
        $problems += "front server PID $($Stack.Server.ProcessId) has no strata.exe child under $($Strata.RootPrefix)"
    }
    else {
        foreach ($fragment in @(Get-MissingFragments $Stack.Engine.CommandLine $Strata.Fragments)) { $problems += "engine PID $($Stack.Engine.ProcessId) command line lacks '$fragment'" }
    }
    return $problems
}

function Invoke-StrataLauncher {
    # The Strata variables are set for the launcher only and restored afterwards, so this shell and anything it
    # starts later keep their own Strata settings (or none). PYTHONUNBUFFERED makes the Python launcher's progress
    # lines arrive as they are printed rather than when its pipe buffer fills.
    param($Strata, [string[]]$Arguments)
    $environment = [ordered]@{
        STRATA_DATA_DIR = $Strata.Root
        STRATA_COMPONENTS_DIR = Join-Path $Strata.Root 'components'
        STRATA_HOME = Join-Path $Strata.Root 'home'
        STRATA_PROFILE_DIR = Join-Path $Strata.Root 'profiles'
        STRATA_RUNTIME_DIR = Join-Path $Strata.Root 'runtime'
        STRATA_STATE_DIR = Join-Path $Strata.Root 'state'
        STRATA_INSTALL_DIR = Join-Path $Strata.Root 'install'
        STRATA_UPDATE_FEED = $Strata.Feed
        STRATA_UPDATE_CHECK = '0'
        STRATA_NO_PATH = '1'
        PYTHONUNBUFFERED = '1'
    }
    $previous = @{}
    foreach ($name in $environment.Keys) { $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
    $savedPreference = $ErrorActionPreference
    try {
        foreach ($name in $environment.Keys) { [Environment]::SetEnvironmentVariable($name, [string]$environment[$name], 'Process') }
        Write-Host "> strata $($Arguments -join ' ')"
        # Continue, not Stop: with 2>&1 Windows PowerShell 5.1 turns each stderr line into an error record.
        $ErrorActionPreference = 'Continue'
        $global:LASTEXITCODE = $null
        & $Strata.Launcher @Arguments 2>&1 | ForEach-Object { Write-Host ([string]$_) }
        $code = $LASTEXITCODE
        if ($null -eq $code) { return -1 }
        return [int]$code
    }
    finally {
        $ErrorActionPreference = $savedPreference
        foreach ($name in $environment.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process') }
    }
}

function Stop-ProcessIfAlive {
    param($Info, $Strata)
    if ($null -eq (Get-Process -Id $Info.ProcessId -ErrorAction SilentlyContinue)) { return }
    Write-Host "Stopping $(Get-KindLabel (Get-ProcessKind $Info $Strata)) PID $($Info.ProcessId) ($($Info.Path))."
    try { Stop-Process -Id $Info.ProcessId -Force }
    catch { if ($null -ne (Get-Process -Id $Info.ProcessId -ErrorAction SilentlyContinue)) { throw } }
}

function Stop-HoldersForced {
    # Order: the supervisor first (so it cannot restart the front server), then the serve.server python, then any
    # strata.exe and strata-vision.exe still alive after 5 seconds.
    param($Strata, [object[]]$Holders)
    $Holders = @($Holders | Where-Object { $null -ne $_ })
    $supervisors = @($Holders | Where-Object { (Get-ProcessKind $_ $Strata) -eq 'supervisor' })
    foreach ($supervisor in $supervisors) { Stop-ProcessIfAlive $supervisor $Strata }
    $servers = @($Holders | Where-Object { (Get-ProcessKind $_ $Strata) -eq 'server' })
    foreach ($server in $servers) { Stop-ProcessIfAlive $server $Strata }
    if ($supervisors.Count + $servers.Count -gt 0) { [void](Wait-ProcessesGone @($Holders | ForEach-Object { $_.ProcessId }) 5) }
    foreach ($child in @($Holders | Where-Object { @('engine', 'vision') -contains (Get-ProcessKind $_ $Strata) })) { Stop-ProcessIfAlive $child $Strata }
}

function Stop-StrataInstall {
    # Stops every process of this install that holds the model: refuse if a front server is busy, ask the launcher
    # first, then stop by process path. Launcher processes are left alone.
    param($Strata)
    $holders = @(Get-ModelHolders $Strata)
    if ($holders.Count -eq 0) { return }
    Assert-HoldersIdle $Strata $holders
    $heldPort = $null -ne (Get-ServingStack (Get-PortOwner $Strata.Port) $Strata)

    $code = Invoke-StrataLauncher $Strata @('launch', '--stop')
    if ($code -ne 0) { Write-Host "strata launch --stop exited with $code; stopping the processes by their paths instead." }
    if (-not (Wait-ProcessesGone @($holders | ForEach-Object { $_.ProcessId }) 10)) {
        Stop-HoldersForced $Strata @(Get-ModelHolders $Strata)
    }
    $left = @(Get-ModelHolders $Strata)
    if ($left.Count -gt 0 -and -not (Wait-ProcessesGone @($left | ForEach-Object { $_.ProcessId }) 10)) {
        $names = @(Get-ModelHolders $Strata | ForEach-Object { "$(Get-KindLabel (Get-ProcessKind $_ $Strata)) PID $($_.ProcessId)" })
        throw "Processes of $($Strata.Root) that hold the model are still running: $($names -join ', ')."
    }
    if ($heldPort -and -not (Wait-PortFree $Strata.Port 30)) {
        throw "Strata stopped, but port $($Strata.Port) is still in use after 30 seconds."
    }
}

function Get-OwnerDescription {
    param($Info)
    $where = 'path unknown'
    if (-not [string]::IsNullOrEmpty($Info.Path)) { $where = $Info.Path }
    return "$($Info.Name) (PID $($Info.ProcessId), $where)"
}

function Get-HolderList {
    param($Strata, [object[]]$Holders)
    return (@($Holders | Where-Object { $null -ne $_ } | ForEach-Object { "$(Get-KindLabel (Get-ProcessKind $_ $Strata)) PID $($_.ProcessId)" }) -join ', ')
}

$strata = Get-StrataProfile $TuneFile
$port = $strata.Port

if ($Status) {
    $owner = Get-PortOwner $port
    $stack = Get-ServingStack $owner $strata
    if ($null -eq $owner) {
        Write-Output "Port ${port}: nothing is listening."
    }
    elseif ($null -ne $stack) {
        $health = Get-ServerHealth $port
        $modelText = [string](Get-JsonMember $health 'model')
        if ([string]::IsNullOrEmpty($modelText)) { $modelText = '(no /health answer)' }
        $loadedText = [string](Get-JsonMember $health 'loaded')
        $engineText = 'no engine child'
        if ($null -ne $stack.Engine) { $engineText = "engine PID $($stack.Engine.ProcessId)" }
        Write-Output "Port ${port}: Strata of $($strata.Root), front server PID $($stack.Server.ProcessId), $engineText, model $modelText, loaded $loadedText."
        if ($null -ne $stack.Engine) {
            $missing = @(Get-MissingFragments $stack.Engine.CommandLine $strata.Fragments)
            if ($missing.Count -eq 0) { Write-Output "All $($strata.Fragments.Count) required settings are on the engine's command line." }
            else { Write-Output "Missing required settings: $($missing -join ', '). Restart it with build\Start-DevStrata.ps1." }
        }
    }
    elseif (Test-DevLlamaServer $owner) {
        Write-Output "Port ${port}: the AG1-dev llama-server (PID $($owner.ProcessId))."
    }
    else {
        Write-Output "Port ${port}: another process, $(Get-OwnerDescription $owner)."
    }
    $strays = @(Get-Strays $strata $stack)
    if ($strays.Count -gt 0) {
        Write-Output "Also running outside the serving stack (holding graphics memory): $(Get-HolderList $strata $strays)."
    }
    $tunes = @(Get-StrataTunes $strata)
    if ($tunes.Count -gt 0) {
        Write-Output "A Strata tune is running: PID $(@($tunes | ForEach-Object { $_.ProcessId }) -join ', '). Start and stop refuse until it ends."
    }
    $launchers = @(Get-InstallProcesses $strata | Where-Object { (Get-ProcessKind $_ $strata) -eq 'launcher' -and -not (Test-Text $_.CommandLine ' tune ') })
    if ($launchers.Count -gt 0) {
        Write-Output "A Strata launcher is running: PID $(@($launchers | ForEach-Object { $_.ProcessId }) -join ', ')."
    }
    exit 0
}

Assert-NoTune $strata

if ($Stop) {
    if (@(Get-ModelHolders $strata).Count -eq 0) {
        Write-Output "No Strata supervisor, server, engine or image helper of $($strata.Root) is running."
        exit 0
    }
    Stop-StrataInstall $strata
    Write-Output "Strata of $($strata.Root) is stopped."
    Write-Output "The next build\Invoke-DevSupervisedRun.ps1 run without -ModelEngine strata starts llama-server again."
    exit 0
}

# Start.
$owner = Get-PortOwner $port
$stack = Get-ServingStack $owner $strata
if ($null -ne $owner) {
    if ($null -ne $stack) {
        $problems = @(Get-StackProblems $stack $strata)
        if ($problems.Count -eq 0) {
            $strays = @(Get-Strays $strata $stack)
            if ($strays.Count -gt 0) {
                # launch --stop would stop the serving stack too, so strays are stopped by their process paths.
                Assert-HoldersIdle $strata $strays
                Write-Host "Stopping processes of $($strata.Root) outside the serving stack: $(Get-HolderList $strata $strays)."
                Stop-HoldersForced $strata $strays
                if (-not (Wait-ProcessesGone @($strays | ForEach-Object { $_.ProcessId }) 10)) {
                    throw "Stray Strata processes are still running: $(Get-HolderList $strata @(Get-Strays $strata $stack))."
                }
            }
            Write-Output "Strata is already serving $([string](Get-JsonMember (Get-ServerHealth $port) 'model')) on port $port with the AG1-dev profile (front server PID $($stack.Server.ProcessId), engine PID $($stack.Engine.ProcessId))."
            exit 0
        }
        Write-Host "Strata holds port $port with other settings ($($problems -join '; ')); restarting it with the profile."
        Stop-StrataInstall $strata
    }
    elseif (Test-DevLlamaServer $owner) {
        if (-not $ReplaceLlamaServer) {
            throw "Port $port is held by the AG1-dev llama-server (PID $($owner.ProcessId)). Pass -ReplaceLlamaServer to stop it and start Strata in its place."
        }
        if (Test-ServerBusy $port) {
            throw "The AG1-dev llama-server (PID $($owner.ProcessId)) is processing a request. Stop the AG1-dev session that uses it (build\Invoke-DevSupervisedRun.ps1 -Stop -Session <id>) or wait until it is idle, then retry."
        }
        Write-Host "Stopping the AG1-dev llama-server (PID $($owner.ProcessId))."
        Stop-Process -Id $owner.ProcessId -Force
        if (-not (Wait-PortFree $port 30)) { throw "The AG1-dev llama-server was stopped, but port $port is still in use after 30 seconds." }
        [void](Wait-ProcessesGone @($owner.ProcessId) 10)
    }
    else {
        throw "Port $port is held by $(Get-OwnerDescription $owner), which is neither this install's Strata front server nor the AG1-dev llama-server. Refusing to stop it."
    }
}

$holders = @(Get-ModelHolders $strata)
if ($holders.Count -gt 0) {
    Write-Host "Stopping processes of $($strata.Root) that hold the model without the port: $(Get-HolderList $strata $holders)."
    Stop-StrataInstall $strata
}

$late = Get-PortOwner $port
if ($null -ne $late) { throw "Port $port was taken by $(Get-OwnerDescription $late) before Strata could start. Refusing to stop it." }

$launchArguments = @('launch') + $strata.Launch + @('--model-path', $strata.ModelPath, '--port', "$port", '--yes', '--no-tui', '--restart')
$exitCode = Invoke-StrataLauncher $strata $launchArguments
if ($exitCode -ne 0) { throw "The Strata launcher exited with code $exitCode. See its output above; check what is left with build\Start-DevStrata.ps1 -Status." }

# The launcher returns once the server reports ready; allow a few seconds for /health and the process tree to settle.
$deadline = (Get-Date).AddSeconds(15)
do {
    $owner = Get-PortOwner $port
    $stack = Get-ServingStack $owner $strata
    if ($null -eq $owner) { $problems = @("nothing listens on port $port") }
    elseif ($null -eq $stack) { $problems = @("port $port is held by $(Get-OwnerDescription $owner), not by a serve.server process under $($strata.RootPrefix)") }
    else { $problems = @(Get-StackProblems $stack $strata) }
    if ($problems.Count -eq 0) { break }
    Start-Sleep -Seconds 1
} while ((Get-Date) -lt $deadline)

if ($problems.Count -gt 0) {
    throw "Strata started but does not match the AG1-dev profile: $($problems -join '; '). The engine was left running; inspect it with build\Start-DevStrata.ps1 -Status and stop it with build\Start-DevStrata.ps1 -Stop."
}

$health = Get-ServerHealth $port
Write-Output "Strata is serving $([string](Get-JsonMember $health 'model')) on port $port (front server PID $($stack.Server.ProcessId), engine PID $($stack.Engine.ProcessId), install $($strata.Root))."
Write-Output "Engine settings: $(Get-EngineFlagSummary $stack.Engine.CommandLine)"
Write-Output "Run goals against it with: build\Invoke-DevSupervisedRun.ps1 ... -ModelEngine strata"
exit 0
