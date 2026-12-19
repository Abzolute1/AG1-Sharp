<#
.SYNOPSIS
The measured task set of design spec 10.8, a first runner (2026-12-04): every task folder here holds task.json (the prompt, the access
level, how approvals are answered, a time cap), workspace/ (the starting files), reference/ (files laid over the start that make a
correct solution) and check.ps1 (a program that decides passed or not from the finished workspace and the final answer, never a model).

.DESCRIPTION
-SelfTest proves every checker with no model: it must fail on the untouched workspace and pass on the reference solution.

Otherwise it runs every task -Runs times through tests/Ag1.LiveSmoke (--local), a Host built from this tree with a scratch data folder
and a fresh scratch workspace per task and run, against the model server already listening on 127.0.0.1:<Port>; it starts no server.
Each run writes artifacts/tasks/<Name>/run-<n>/results.json and a summary.md. Reusing a run directory is refused so earlier evidence stays intact.
Use -Only with find-fact, csv-edit, many-reads, todo-job or long-recall for data-only checks.
Other tasks can execute generated code under the current user's rights. Run those only in a disposable
environment with -AllowHostChecks. Approvals are denied unless -Approval task explicitly opts into each task's policy.

.EXAMPLE
powershell -File tests/tasks/run-tasks.ps1 -SelfTest
powershell -File tests/tasks/run-tasks.ps1 -Only find-fact -Name qwen36-before -Model Qwen3.6-35B-A3B-UD-Q4_K_XL -Port 8080 -Runs 3
#>
param(
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9._-]*$')]
    [string]$Name,
    [ValidateSet('none', 'edits', 'task')]
    [string]$Approval = 'none',
    [switch]$AllowHostChecks,
    [string]$Model = 'local',
    [int]$Port = 8080,
    [ValidateRange(1024, 10000000)]
    [int]$ContextWindow,
    [ValidateRange(1, 999)]
    [int]$Runs = 3,
    [string[]]$Only,
    [switch]$SelfTest,
    # The rig to run, when not this tree's Debug build (a copy, so that the tree can be built again while a run goes on).
    [string]$Exe,
    # Where artifacts\tasks lies, when not in this tree (a worktree's path is too long for the sandbox's temp folder).
    [string]$Artifacts
)
Set-StrictMode -Version 2
# Native programs write to stderr; that is not a failure of this script.
$ErrorActionPreference = 'Continue'
$here = $PSScriptRoot
. (Join-Path $here 'ReadEvidence.ps1')
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
if (-not $Artifacts) { $Artifacts = Join-Path $repo 'artifacts' }
$tasks = @(Get-ChildItem $here -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'task.json') } | Where-Object { -not $Only -or $Only -contains $_.Name })

if (-not $tasks.Count) { throw 'No matching tasks.' }
foreach ($requested in $Only) {
    if ($requested -notin $tasks.Name) { throw "Unknown task: $requested" }
}
$readOnlyChecks = 'find-fact', 'csv-edit', 'many-reads', 'todo-job', 'long-recall'
if (-not $SelfTest -and -not $AllowHostChecks -and @($tasks | Where-Object { $_.Name -notin $readOnlyChecks }).Count) {
    throw "Some checkers execute model-written code outside the sandbox. Use -Only with data-only tasks ($readOnlyChecks), or -AllowHostChecks in a disposable environment."
}

function Copy-Tree([string]$from, [string]$to) {
    if (Test-Path $from) { Copy-Item -Recurse -Force (Join-Path $from '*') $to }
    Get-ChildItem $to -Recurse -Filter '.keep' -File -Force | Remove-Item -Force
}

function Invoke-Check([string]$task, [string]$workspace, [string]$final) {
    $ErrorActionPreference = 'Stop'
    try {
        $global:LASTEXITCODE = 1
        $out = & (Join-Path $task 'check.ps1') -Workspace $workspace -Task $task -Final $final 2>&1
        [pscustomobject]@{ Passed = ($LASTEXITCODE -eq 0); Why = (($out | Out-String).Trim()) }
    } catch {
        [pscustomobject]@{ Passed = $false; Why = "Checker error: $($_.Exception.Message)" }
    }
}

$scratch = Join-Path $Artifacts ('tasks\scratch\' + [Guid]::NewGuid().ToString('N'))

if ($SelfTest) {
    try { & (Join-Path $here 'Test-ReadEvidence.ps1') } catch { throw "Read evidence self-test failed. $_" }
    $bad = 0
    foreach ($t in $tasks) {
        foreach ($case in 'start', 'reference') {
            $ws = Join-Path $scratch "selftest-$($t.Name)-$case"
            New-Item -ItemType Directory -Path $ws -ErrorAction Stop | Out-Null
            Copy-Tree (Join-Path $t.FullName 'workspace') $ws
            $final = ''
            if ($case -eq 'reference') {
                Copy-Tree (Join-Path $t.FullName 'reference') $ws
                $answer = Join-Path $ws 'answer.txt'
                if (Test-Path $answer) { $final = [IO.File]::ReadAllText($answer); Remove-Item $answer }
            }
            $r = Invoke-Check $t.FullName $ws $final
            $right = $r.Passed -eq ($case -eq 'reference')
            if (-not $right) { $bad++ }
            '{0,-12} {1,-9} {2}  {3}' -f $t.Name, $case, ($(if ($right) { 'as it must' } else { 'WRONG' })), ($r.Why -split "`n" | Select-Object -First 1)
        }
    }
    if ($bad) { "$bad checker results are wrong"; exit 1 }
    'every checker fails on its start and passes on its reference'
    exit 0
}

if (-not $Name) { throw '-Name is required for a run' }
$client = New-Object Net.Sockets.TcpClient
try { $client.Connect('127.0.0.1', $Port) } catch { throw "no server listens on 127.0.0.1:$Port; the runner starts none" } finally { $client.Dispose() }

$exe = if ($Exe) { $Exe } else { Join-Path $repo 'tests\Ag1.LiveSmoke\bin\Debug\net10.0-windows10.0.26100.0\Ag1.LiveSmoke.exe' }
if (-not (Test-Path $exe)) { throw "build tests/Ag1.LiveSmoke first: $exe" }
$props = Invoke-RestMethod "http://127.0.0.1:$Port/props" -TimeoutSec 10
$advertised = [int]$props.default_generation_settings.n_ctx
if ($advertised -lt 1024) { throw 'The server did not report a usable context size.' }
if (-not $ContextWindow) { $ContextWindow = [Math]::Min(200000, $advertised) }
if ($ContextWindow -gt $advertised) { throw 'The requested window exceeds the server context size.' }
$sampling = $props.default_generation_settings.params | Select-Object temperature, top_k, top_p, min_p, seed, repeat_penalty, presence_penalty
$meta = [ordered]@{
    commit = (git -C $repo rev-parse HEAD).Trim()
    dirty = [bool](git -C $repo status --porcelain --untracked-files=no)
    model = $Model
    modelFile = [IO.Path]::GetFileName($props.model_path)
    approvalPolicy = $Approval
    allowHostChecks = [bool]$AllowHostChecks
    contextSize = $ContextWindow
    serverContextSize = $advertised
    maxOutput = [Math]::Min(32768, [Math]::Floor($ContextWindow / 4))
    sampling = $sampling
    port = $Port
    started = (Get-Date).ToString('o')
}

function Read-Usage([string]$file) {
    $usage = $null; $finish = $null
    foreach ($line in [IO.File]::ReadLines($file)) {
        if (-not $line.StartsWith('data: {')) { continue }
        $d = $line.Substring(6) | ConvertFrom-Json
        if ($d.PSObject.Properties['usage'] -and $d.usage) { $usage = $d.usage }
        foreach ($c in @($d.choices)) { if ($c -and $c.finish_reason) { $finish = $c.finish_reason } }
    }
    [pscustomobject]@{ In = $(if ($usage) { [int]$usage.prompt_tokens } else { 0 }); Out = $(if ($usage) { [int]$usage.completion_tokens } else { 0 }); Finish = $finish }
}

# The data folder's path is kept short (2026-12-04): a contained process's TEMP lies about 140 characters below it
# (sessions\<id>\scratch-t2\profile\AppData\Local\Packages\<container>\AC\Temp), and once that passes 260 characters every
# Windows PowerShell command in the sandbox hangs until its time limit while cmd still works.
$short = Join-Path $Artifacts ('tasks\s' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$longest = (Join-Path $short '99999\d').Length + 140
if ($longest -ge 255) { throw "the worktree's path is too long for the sandbox's temp folder ($longest characters); run from a shorter checkout" }

$failures = 0
for ($run = 1; $run -le $Runs; $run++) {
    $runDir = Join-Path $Artifacts "tasks\$Name\run-$run"
    if (Test-Path -LiteralPath $runDir) { throw "Run already exists. Choose a new -Name to preserve $runDir" }
    New-Item -ItemType Directory -Path $runDir -ErrorAction Stop | Out-Null
    $results = @()
    $index = 0
    foreach ($t in $tasks) {
        $index++
        $spec = Get-Content (Join-Path $t.FullName 'task.json') -Raw | ConvertFrom-Json
        $out = Join-Path $runDir $t.Name
        $ws = Join-Path $short ('{0}{1:d2}\w' -f $run, $index)
        $data = Join-Path $short ('{0}{1:d2}\d' -f $run, $index)
        foreach ($d in $ws, $data, $out) { if (Test-Path -LiteralPath $d) { throw "Scratch path already in use: $d" } }

        # The Host makes its data folder itself.
        foreach ($d in $ws, $out) { New-Item -ItemType Directory -Path $d -ErrorAction Stop | Out-Null }
        Copy-Tree (Join-Path $t.FullName 'workspace') $ws
        $prompts = Join-Path $out 'prompt.txt'
        [IO.File]::WriteAllText($prompts, $spec.prompt)
        $policy = if ($Approval -eq 'task') { $spec.approve } else { $Approval.ToLowerInvariant() }
        $started = Get-Date
        $global:LASTEXITCODE = 1
        & $exe --local --data $data --workspace $ws --prompts $prompts --out $out --access $spec.access --approve $policy --max-minutes $spec.minutes --base-url "http://127.0.0.1:$Port" --model $Model --context-window $ContextWindow *> (Join-Path $out 'trial.log')
        $trialExit = $LASTEXITCODE
        $wall = [int]((Get-Date) - $started).TotalSeconds
        $final = if (Test-Path (Join-Path $out 'final.txt')) { [IO.File]::ReadAllText((Join-Path $out 'final.txt')) } else { '' }
        $turn = Select-String -LiteralPath (Join-Path $out 'turns.txt') -Pattern '^turn 1: (\w+), (\d+) requests, \d+ s, error (\S+)' -ErrorAction SilentlyContinue | Select-Object -Last 1
        $check = if ($trialExit -ne 0) {
            [pscustomobject]@{ Passed = $false; Why = "Trial exited with code $trialExit" }
        } elseif (-not $turn -or $turn.Matches[0].Groups[1].Value -ne 'EndTurn' -or $turn.Matches[0].Groups[3].Value -ne 'none') {
            [pscustomobject]@{ Passed = $false; Why = 'Trial did not complete a clean turn' }
        } else {
            Invoke-Check $t.FullName $ws $final
        }
        $answerPassed = $check.Passed
        $events = @(if (Test-Path (Join-Path $out 'journal.jsonl')) { Get-Content (Join-Path $out 'journal.jsonl') | ForEach-Object { $_ | ConvertFrom-Json } })
        $evidence = $null
        if ($t.Name -in 'long-recall', 'many-reads') {
            try {
                $digest = if ($answerPassed -and $t.Name -eq 'long-recall') {
                    (Get-FileHash -LiteralPath (Join-Path $ws 'report.txt') -Algorithm SHA256 -ErrorAction Stop).Hash
                } else { $null }
                $evidence = Get-ReadEvidenceProblem $t.FullName $events $digest
            } catch {
                $evidence = "Cannot verify read evidence. $($_.Exception.Message)"
            }
            if ($evidence -and $answerPassed) {
                $check = [pscustomobject]@{ Passed = $false; Why = $evidence }
            }
        }
        if (-not $check.Passed) { $failures++ }
        $usages = @(Get-ChildItem (Join-Path $out 'responses') -Filter *.sse -ErrorAction SilentlyContinue | ForEach-Object { Read-Usage $_.FullName })
        $calls = [ordered]@{}; $events | Where-Object { $_.type -eq 'op.proposed' } | Group-Object { $_.payload.kind } | Sort-Object Name | ForEach-Object { $calls[$_.Name] = $_.Count }
        $refused = [ordered]@{}; $events | Where-Object { $_.type -eq 'op.failed' } | Group-Object { $_.payload.errorCode } | Sort-Object Name | ForEach-Object { $refused[$_.Name] = $_.Count }
        $denied = @($events | Where-Object { $_.type -match 'denied|refused' }).Count
        $results += [pscustomobject][ordered]@{
            task = $t.Name
            approval = $policy
            exitCode = $trialExit
            passed = $check.Passed
            answerPassed = $answerPassed
            readEvidenceProblem = $evidence
            why = $(if ($check.Passed) { $null } else { $check.Why })
            ended = $(if ($turn) { $turn.Matches[0].Groups[1].Value } else { 'no end' })
            requests = $usages.Count
            toolCalls = $calls
            failedByCode = $refused
            deniedOrRefusedEvents = $denied
            tokensIn = $(if ($usages.Count) { ($usages | Measure-Object In -Sum).Sum } else { 0 })
            tokensOut = $(if ($usages.Count) { ($usages | Measure-Object Out -Sum).Sum } else { 0 })
            missingUsage = @($usages | Where-Object { $_.In -eq 0 }).Count
            insufficientOutputRoom = @($usages | Where-Object { $_.In + $meta.maxOutput -gt $ContextWindow }).Count
            exceededWindow = @($usages | Where-Object { $_.In + $_.Out -gt $ContextWindow }).Count
            largestRequest = $(if ($usages.Count) { ($usages | Measure-Object In -Maximum).Maximum } else { 0 })
            cutAtLimit = @($usages | Where-Object { $_.Finish -eq 'length' }).Count
            compactions = @($events | Where-Object { $_.type -eq 'compaction.completed' }).Count
            reductions = @($events | Where-Object { $_.type -eq 'context.reduced' }).Count
            setAsideResults = (Get-ChildItem (Join-Path $out 'requests') -Filter *.json -ErrorAction SilentlyContinue | Select-Object -Last 1 | Select-String -Pattern 'artifact: art_' -AllMatches | ForEach-Object { $_.Matches.Count } | Measure-Object -Sum).Sum
            retries = @($events | Where-Object { $_.type -eq 'turn.retry_scheduled' }).Count
            wallSeconds = $wall
        }
        "{0} run {1} {2}: {3}, {4} requests, {5} s" -f $Name, $run, $t.Name, $(if ($check.Passed) { 'passed' } else { 'FAILED' }), $usages.Count, $wall
    }
    $doc = [ordered]@{ run = $run; meta = $meta; tasks = $results }
    [IO.File]::WriteAllText((Join-Path $runDir 'results.json'), ($doc | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
    $lines = @("# $Name run $run", '', "commit $($meta.commit), model file $($meta.modelFile)", '', '| task | passed | ended | requests | tool calls | failed | tokens in/out | largest | short of output reserve | exceeded window | wall s |', '|---|---|---|---|---|---|---|---|---|---|---|')
    foreach ($r in $results) { $lines += '| {0} | {1} | {2} | {3} | {4} | {5} | {6}/{7} | {8} | {9} | {10} | {11} |' -f $r.task, $r.passed, $r.ended, $r.requests, (($r.toolCalls.Values | Measure-Object -Sum).Sum), (($r.failedByCode.Values | Measure-Object -Sum).Sum), $r.tokensIn, $r.tokensOut, $r.largestRequest, $r.insufficientOutputRoom, $r.exceededWindow, $r.wallSeconds }
    foreach ($result in $results) {
        if ($result.readEvidenceProblem) {
            $lines += ''
            $lines += "**$($result.task)** $($result.readEvidenceProblem)"
        }
    }
    [IO.File]::WriteAllText((Join-Path $runDir 'summary.md'), (($lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
}
if ($failures) { "$failures trials failed"; exit 1 }
'done'
