[CmdletBinding(DefaultParameterSetName = 'status')]
param(
    [Parameter(Mandatory, ParameterSetName = 'launch')]
    [switch]$Launch,

    [Parameter(Mandatory, ParameterSetName = 'status')]
    [switch]$Status,

    [Parameter(Mandatory, ParameterSetName = 'worker')]
    [switch]$Worker
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Dedicated comparison harness. It deliberately shares AG1-dev's already-running Qwen 4 llama.cpp server and its
# sampling flags, but it has a separate workspace, Qwen Code home, chat record, and stdout/stderr logs. It never calls
# the production AG1 Sharp installation or changes the AG1-dev payload.
$repo = Split-Path -Parent $PSScriptRoot
$workspace = (Join-Path $env:USERPROFILE 'Documents\AG1-dev-workspaces\glasswake-qwen-code-compare')
$qwenHome = (Join-Path $env:USERPROFILE 'Documents\AG1-dev-qwen-code-home')
$runs = (Join-Path $env:USERPROFILE 'Documents\AG1-dev-qwen-code-runs')
$promptFile = Join-Path $workspace 'benchmark-prompt.md'
$qwen = (Join-Path $env:USERPROFILE 'AppData\Roaming\npm\qwen.cmd')
$model = 'ag1-local-qwen4-35b'
$baseUrl = 'http://127.0.0.1:8080/v1'
$workerScript = $PSCommandPath

function Get-ComparisonWorkers {
    @(Get-CimInstance Win32_Process -Filter "Name = 'pwsh.exe'" | Where-Object {
        $_.CommandLine -and $_.CommandLine.Contains('Invoke-QwenCodeGlasswakeComparison.ps1') -and $_.CommandLine.Contains('-Worker')
    })
}

if ($Status) {
    $workers = @(Get-ComparisonWorkers)
    [pscustomobject]@{
        Workspace = $workspace
        QwenHome = $qwenHome
        Prompt = $promptFile
        Endpoint = $baseUrl
        Model = $model
        WorkerPids = @($workers | ForEach-Object ProcessId)
        Logs = $runs
    } | Format-List
    exit
}

if ($PSBoundParameters.ContainsKey('Worker')) {
    $env:USERPROFILE = $qwenHome
    $env:HOME = $qwenHome
    $env:OPENAI_API_KEY = 'local-no-key'
    $env:OPENAI_BASE_URL = $baseUrl
    $env:OPENAI_MODEL = $model
    $env:QWEN_DEFAULT_AUTH_TYPE = 'openai'

    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $stdout = Join-Path $runs "glasswake-qwen-code-$stamp.stream.jsonl"
    $stderr = Join-Path $runs "glasswake-qwen-code-$stamp.stderr.log"
    $prompt = Get-Content -LiteralPath $promptFile -Raw

    # Select the configured provider model rather than supplying --model / --openai-base-url on the CLI. Those CLI
    # overrides create Qwen Code's raw runtime model and silently bypass the provider's context/output configuration.
    & $qwen --auth-type openai --approval-mode yolo --chat-recording true --output-format stream-json --include-partial-messages --prompt $prompt 1> $stdout 2> $stderr
    exit $LASTEXITCODE
}

if (-not (Test-Path -LiteralPath $workspace -PathType Container)) { throw "Comparison workspace missing: $workspace" }
if (-not (Test-Path -LiteralPath $promptFile -PathType Leaf)) { throw "Comparison prompt missing: $promptFile" }
if (-not (Test-Path -LiteralPath $qwen -PathType Leaf)) { throw "Qwen Code launcher missing: $qwen" }
$existingWorkers = @(Get-ComparisonWorkers)
if ($existingWorkers.Count -gt 0) { throw 'Qwen Code comparison is already running.' }

$slots = @(Invoke-RestMethod -Uri 'http://127.0.0.1:8080/slots' -TimeoutSec 3)
if (@($slots | Where-Object { $_.is_processing -eq $true }).Count -gt 0) {
    throw 'The shared Qwen 4 llama.cpp backend is busy. Leave the existing AG1-dev run intact; launch this comparison when it becomes idle.'
}

$process = Start-Process -FilePath (Get-Command pwsh -ErrorAction Stop).Source -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $workerScript, '-Worker') -WorkingDirectory $workspace -WindowStyle Hidden -PassThru
[pscustomobject]@{
    State = 'started'
    WorkerPid = $process.Id
    Workspace = $workspace
    Logs = $runs
    Model = $model
    Endpoint = $baseUrl
} | Format-List
