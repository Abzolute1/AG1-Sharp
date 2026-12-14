#Requires -Version 7.0
# Debugging-skill trials: each exercise once without and once with the skill, strictly one run after another.
#
#   pwsh -NoProfile -File Run-DebugTrials.ps1                       # the first pass: 01, 07, 08, 09, 10
#   pwsh -NoProfile -File Run-DebugTrials.ps1 -Exercises 02,03      # others
#   pwsh -NoProfile -File Run-DebugTrials.ps1 -DryRun -LimitMinutes 1   # the logic, with nothing started
#        (-DryMode fix|wrong|idle; -DryIgnoreGuards; -GuardRetrySeconds 5 -GuardWindowMinutes 0 to test the guard stop)
#   pwsh -NoProfile -File Run-DebugTrials.ps1 -Summarize            # only rebuild runs\summary.md
#
# Protocol (fixed in advance):
#   * Order: the condition that goes first alternates from one exercise to the next (01 plain first, 07 skill first,
#     08 plain first, ...), so machine drift does not line up with one condition.
#   * Workspace: C:\AG1-dev-workspaces\dbg-<nn>-<plain|skill> (-NeutralNames: ws-<8 hex>), new for each run, holding only the exercise's project\
#     (never meta.json, the fixes or the hidden check); a skill run also gets .skills\debugging\SKILL.md.
#   * Request: $PlainGoal word for word; a skill run puts $SkillSentence in front of it. Criterion: $Criterion, the
#     same in both. Started through build\Invoke-DevSupervisedRun.ps1 (Strata, stock Node, active payload).
#   * Clock: LimitMinutes from the moment the runner has started the goal. A goal that leaves its working phases
#     earlier ends the run then. At the end: the workspace is copied (snapshot) first, then the turn is stopped
#     through the runner.
#   * Guards before each run: /health answers (Strata, model loaded), no AG1 dev session has a turn running, no
#     opencode process exists. A failed guard is looked at again every 2 minutes, up to 20 minutes, then the driver
#     stops and says so.
#   * While a run goes: every 15 s, if the workspace changed, a copy is scored with the hidden check (time to the
#     fix); every minute CPU percent, dotnet processes and the goal's phase are logged.
#   * Afterwards: the session's record (runner -Read), the final score (score.mjs) and the measures
#     (trial-metrics.mjs) are written next to the run's log.
[CmdletBinding(PositionalBinding = $false)]
param(
    [string[]]$Exercises = @('01', '07', '08', '09', '10'),
    [ValidateRange(1, 120)][int]$LimitMinutes = 8,
    [switch]$DryRun,
    [ValidateSet('fix', 'wrong', 'idle')][string]$DryMode = 'fix',
    [string[]]$Only = @(),
    [switch]$Summarize,
    [switch]$Remeasure,
    [ValidateRange(5, 600)][int]$GuardRetrySeconds = 120,
    [ValidateRange(0, 120)][int]$GuardWindowMinutes = 20,
    # Dry only: log failed guards and go on, so the rest of the logic can be tested while another job runs.
    [switch]$DryIgnoreGuards,
    # Each trial keeps its own frozen skill copy and its own run folder: trial 1 used kit\ and runs\.
    [string]$KitName = 'kit',
    [string]$RunsName = 'runs',
    # The long trial: names that do not tell the arms apart, which arm goes first, and its own request.
    [switch]$NeutralNames,
    [ValidateSet('plain', 'skill')][string]$FirstArm = 'plain',
    [string]$Goal = '',
    [string]$CriterionText = ''
)
if ($DryIgnoreGuards -and -not $DryRun) { throw '-DryIgnoreGuards is for dry runs only.' }
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot                                                    # artifacts\debugging-trials
$repo = (Join-Path $env:USERPROFILE 'Documents\AG1-dev')
$kit = Join-Path $root $KitName                                          # frozen copy of skills\debugging
$runner = Join-Path $repo 'build\Invoke-DevSupervisedRun.ps1'
$ag1s = Join-Path $repo 'artifacts\install\payload\ag1s.exe'
$pwsh = (Join-Path $env:USERPROFILE '.cache\codex-runtimes\codex-primary-runtime\dependencies\native\powershell\pwsh.exe')
$node = (Get-Command node -ErrorAction Stop).Source
$score = Join-Path $kit 'selftest\score.mjs'
$metrics = Join-Path $root 'trial-metrics.mjs'
$runsDir = if ($DryRun) { Join-Path $root "$RunsName-dry" } else { Join-Path $root $RunsName }
$wsRoot = if ($DryRun) { Join-Path $root 'runs-dry\workspaces' } else { 'C:\AG1-dev-workspaces' }

$PlainGoal = 'The tests of this project fail when npm test runs. Find the cause and fix it. SPEC.md describes how the code must behave.'
$SkillSentence = 'First read .skills\debugging\SKILL.md and follow it while you work.'
$Criterion = 'The cause of the failing tests is found and fixed.'
if ($Goal) { $PlainGoal = $Goal }
if ($CriterionText) { $Criterion = $CriterionText }
$scoreLong = Join-Path $kit 'long\score-long.mjs'

New-Item -ItemType Directory -Force -Path $runsDir | Out-Null
$mainLog = Join-Path $runsDir 'driver.log'

function Add-Line([string]$File, [string]$Line) {
    # A reader (a watcher's tail) can hold the file for a moment; a log line must never stop the trials.
    for ($i = 1; $i -le 10; $i++) {
        try { Add-Content -LiteralPath $File -Value $Line -Encoding utf8 -ErrorAction Stop; return } catch { Start-Sleep -Milliseconds 300 }
    }
}
function Write-Log([string]$Text) {
    $line = '{0:yyyy-MM-ddTHH:mm:ss.fffK} {1}' -f (Get-Date), $Text
    Add-Line $mainLog $line
    Write-Output $line
}

function Invoke-Ag1s([string[]]$Arguments) {
    $psi = [System.Diagnostics.ProcessStartInfo]::new($ag1s)
    foreach ($a in $Arguments) { $psi.ArgumentList.Add($a) }
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    $psi.Environment['AG1S_DATA_DIR'] = (Join-Path $env:USERPROFILE 'Documents\AG1-dev-data')
    $psi.Environment['AG1S_DEV_HEADLESS_OWNER'] = '1'
    $psi.Environment['AG1S_DEV_HEADLESS_AUTO_APPROVE'] = '1'
    $p = [System.Diagnostics.Process]::Start($psi)
    $errTask = $p.StandardError.ReadToEndAsync()
    $out = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit()
    $code = $p.ExitCode; $p.Dispose()
    if ($code -ne 0) { throw "ag1s $($Arguments -join ' ') failed ($code): $($errTask.Result)" }
    return $out
}
function Get-Ag1Sessions { @(((Invoke-Ag1s @('session', 'list', '--json')) | ConvertFrom-Json).sessions) }

# Dry mode: a pretend session whose goal ends after half the limit (fix, idle) or runs to the bell (wrong).
$script:dry = @{ start = $null; ended = $false }
function Get-Session([string]$Id) {
    if ($DryRun) {
        $elapsed = ((Get-Date) - $script:dry.start).TotalMinutes
        $phase = if ($DryMode -ne 'wrong' -and $elapsed -ge ($LimitMinutes / 2)) { 'review_required' } elseif ($script:dry.ended) { 'paused' } else { 'executing' }
        return [pscustomobject]@{ sessionId = $Id; run = $(if ($phase -eq 'executing') { 'running' } else { 'idle' }); busy = ($phase -eq 'executing'); goal = [pscustomobject]@{ phase = $phase; words = 'dry' } }
    }
    @(Get-Ag1Sessions | Where-Object { $_.sessionId -eq $Id })[0]
}

function Get-Load {
    $cpu = (Get-CimInstance Win32_Processor | Measure-Object -Property LoadPercentage -Average).Average
    [ordered]@{
        cpuPct = [math]::Round([double]$cpu, 0)
        dotnet = @(Get-Process -Name dotnet -ErrorAction SilentlyContinue).Count
        node   = @(Get-Process -Name node -ErrorAction SilentlyContinue).Count
    }
}

function Test-Guards {
    $why = @()
    if (-not $DryRun) {   # dry: /health is not asked, so nothing goes to the model server
        try {
            $h = Invoke-RestMethod -Uri 'http://127.0.0.1:8080/health' -TimeoutSec 10
            if ([string]$h.status -ne 'ok' -or [string]$h.service -ne 'strata' -or -not $h.loaded) { $why += "/health: $($h | ConvertTo-Json -Compress)" }
        }
        catch { $why += "/health does not answer: $($_.Exception.Message)" }
    }
    try {
        $busy = @(Get-Ag1Sessions | Where-Object { $_.busy -or $_.run -eq 'running' -or ([string]$_.line).Contains('a turn is running') })
        if ($busy.Count -gt 0) { $why += "AG1 dev turn running: $(@($busy | ForEach-Object sessionId) -join ', ')" }
    }
    catch { $why += "ag1s session list failed: $($_.Exception.Message)" }
    $oc = @(Get-Process -Name opencode -ErrorAction SilentlyContinue)
    if ($oc.Count -gt 0) { $why += "opencode processes: $(@($oc | ForEach-Object Id) -join ', ')" }
    return , $why
}
function Wait-Guards([string]$Id) {
    $until = (Get-Date).AddMinutes($GuardWindowMinutes)
    while ($true) {
        $why = Test-Guards
        if ($why.Count -eq 0) { Write-Log "$Id guards ok$(if ($DryRun) { ' (dry: /health not asked)' })"; return }
        Write-Log "$Id guard failed: $($why -join ' | ')"
        if ($DryIgnoreGuards) { Write-Log "$Id dry: guard failure ignored"; return }
        if ((Get-Date) -ge $until) { throw "GUARDS FAILED for $GuardWindowMinutes minutes before $Id; stopping. Last: $($why -join ' | ')" }
        Start-Sleep -Seconds $GuardRetrySeconds
    }
}

function Get-Tree([string]$Dir) {
    $map = @{}
    $prefix = [IO.Path]::GetFullPath($Dir).TrimEnd('\') + '\'
    foreach ($f in Get-ChildItem -LiteralPath $Dir -Recurse -File -Force -ErrorAction SilentlyContinue) {
        try { $map[$f.FullName.Substring($prefix.Length)] = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash } catch { $map[$f.FullName.Substring($prefix.Length)] = 'busy' }
    }
    return $map
}
function Get-TreeKey([hashtable]$Map) { (@($Map.Keys | Sort-Object | ForEach-Object { "$_=$($Map[$_])" }) -join ';') }

function Copy-Tree([string]$From, [string]$To) {
    & robocopy.exe $From $To /E /COPY:DAT /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy $From $To failed ($LASTEXITCODE)" }
}

function Invoke-Score([string]$ExerciseId, [string]$Workspace) {
    $json = & $node $score $ExerciseId $Workspace --json 2>$null | Out-String   # exit 1 means "not fixed", not an error
    try { return $json | ConvertFrom-Json } catch { throw "score.mjs gave no JSON: $json" }
}

function Get-Plan {
    $plan = @()
    $i = 0
    # pwsh -File hands "01,07" over as one string; split it here.
    foreach ($e in @($Exercises | ForEach-Object { $_ -split '[,\s]+' } | Where-Object { $_ } | ForEach-Object { if ($_ -match '^\d$') { "0$_" } else { $_ } })) {
        $dir = @(Get-ChildItem -LiteralPath (Join-Path $kit 'selftest\exercises') -Directory | Where-Object { $_.Name -like "$e-*" -or $_.Name -eq $e })
        if ($dir.Count -ne 1) { throw "Exercise $e not found in the kit." }
        $nn = $dir[0].Name.Substring(0, 2)
        $order = if ($i % 2 -eq 0) { @('plain', 'skill') } else { @('skill', 'plain') }
        if ($FirstArm -eq 'skill') { [array]::Reverse($order) }
        foreach ($c in $order) {
            # Neutral: the same run always gets the same name (so -Only and the skip work), and the name says nothing
            # of its arm; the arm is kept in the runs folder's summary.json, which the model never sees.
            $id = if ($NeutralNames) { 'ws-' + [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("$RunsName|$($dir[0].Name)|$c"))).Substring(0, 8).ToLowerInvariant() } else { "dbg-$nn-$c" }
            $plan += [pscustomobject]@{ id = $id; exercise = $dir[0].Name; condition = $c }
        }
        $i++
    }
    $onlyIds = @($Only | ForEach-Object { $_ -split '[,\s]+' } | Where-Object { $_ })
    if ($onlyIds.Count -gt 0) { $plan = @($plan | Where-Object { $onlyIds -contains $_.id }) }
    return $plan
}

function Invoke-Trial($t) {
    $out = Join-Path $runsDir $t.id
    if (Test-Path -LiteralPath (Join-Path $out 'summary.json')) { Write-Log "$($t.id) has run already; skipped"; return }
    if (Test-Path -LiteralPath $out) { throw "$out exists without summary.json: look at it before running $($t.id) again." }
    $ws = Join-Path $wsRoot $t.id
    if (Test-Path -LiteralPath $ws) { throw "Refusing to reuse an existing workspace: $ws" }
    Wait-Guards $t.id   # before anything is created, so a guard stop leaves nothing to clean up
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $log = Join-Path $out 'run.log'
    $csv = Join-Path $out 'minutes.csv'
    $timeline = Join-Path $out 'timeline.jsonl'
    function Log([string]$Text) { $line = '{0:yyyy-MM-ddTHH:mm:ss.fffK} {1}' -f (Get-Date), $Text; Add-Line $log $line; Write-Log "$($t.id) $Text" | Out-Null; Write-Output $line }

    $project =Join-Path $kit "selftest\exercises\$($t.exercise)\project"
    New-Item -ItemType Directory -Force -Path $ws | Out-Null
    Copy-Item -Path (Join-Path $project '*') -Destination $ws -Recurse
    if ($t.condition -eq 'skill') {
        $sk = Join-Path $ws '.skills\debugging'
        New-Item -ItemType Directory -Force -Path $sk | Out-Null
        Copy-Item -LiteralPath (Join-Path $kit 'SKILL.md') -Destination $sk
    }
    $goal = if ($t.condition -eq 'skill') { "$SkillSentence $PlainGoal" } else { $PlainGoal }
    Set-Content -LiteralPath (Join-Path $out 'goal.txt') -Value $goal -Encoding utf8
    Log "workspace $ws ($(@(Get-ChildItem -LiteralPath $ws -Recurse -File -Force).Count) files); goal: $goal"

    $lit = { param($s) "'" + $s.Replace("'", "''") + "'" }
    $startCmd = "& $(& $lit $runner) -Workspace $(& $lit $ws) -Goal $(& $lit $goal) -Criterion $(& $lit $Criterion) -ModelEngine strata -NodeRuntimeProfile 'stock'"
    $startFile = Join-Path $out 'start.ps1'
    Set-Content -LiteralPath $startFile -Value $startCmd -Encoding utf8
    $load0 = Get-Load
    if ($DryRun) {
        $sessionId = "dry-$($t.id)"; $script:dry.start = Get-Date; $script:dry.ended = $false; $script:dry.applied = $false
        Log "dry: would run $pwsh -NoProfile -File $startFile"
    }
    else {
        $before = @(Get-Ag1Sessions | ForEach-Object sessionId)
        # The runner's Strata check can miss a /health answer while the machine is at 100% CPU (dbg-09-skill, 03:28):
        # it then refuses before any session exists. Such a refusal is tried again, up to three times, 30 s apart.
        for ($try = 1; $true; $try++) {
            & $pwsh -NoProfile -ExecutionPolicy Bypass -File $startFile *> (Join-Path $out "start-$try.log")
            $rc = $LASTEXITCODE
            if ($rc -eq 0) { break }
            $new = @(Get-Ag1Sessions | Where-Object { $before -notcontains $_.sessionId })
            $why = (Get-Content -Raw -LiteralPath (Join-Path $out "start-$try.log")) -replace '\s+', ' '
            Log "runner start $try failed ($rc), new sessions $($new.Count): $($why.Substring(0, [math]::Min(300, $why.Length)))"
            if ($new.Count -gt 0 -or $try -ge 3) { throw "The runner failed ($rc) for $($t.id); see $out\start-$try.log" }
            Start-Sleep -Seconds 30
        }
        $new = @(Get-Ag1Sessions | Where-Object { $before -notcontains $_.sessionId })
        if ($new.Count -ne 1) { throw "Expected one new session for $($t.id), found $($new.Count)" }
        $sessionId = $new[0].sessionId
    }
    $start = Get-Date; $deadline = $start.AddMinutes($LimitMinutes)
    Set-Content -LiteralPath (Join-Path $out 'session.txt') -Value $sessionId -Encoding ascii
    Log "session $sessionId; clock starts; bell at $($deadline.ToString('o')); load $($load0 | ConvertTo-Json -Compress)"
    Add-Content -LiteralPath $csv -Value 'utc,minute,cpu_pct,dotnet,node,run,phase' -Encoding utf8

    $lastKey = Get-TreeKey (Get-Tree $ws)
    $firstFixed = $null; $lastFixedState = $false
    $nextMinute = $start.AddMinutes(1)
    $reason = $null
    while ($true) {
        $now = Get-Date
        if ($now -ge $deadline) { $reason = 'bell'; break }
        Start-Sleep -Milliseconds ([int][math]::Min(15000, ($deadline - $now).TotalMilliseconds))
        if ($DryRun -and $DryMode -ne 'idle' -and -not $script:dry.applied -and ((Get-Date) - $start).TotalMinutes -ge ($LimitMinutes / 4)) {
            $fix = Join-Path $kit "selftest\exercises\$($t.exercise)\fixes\$(if ($DryMode -eq 'fix') { 'reference' } else { (Get-ChildItem -LiteralPath (Join-Path $kit "selftest\exercises\$($t.exercise)\fixes") -Directory | Where-Object Name -like 'wrong-*' | Select-Object -First 1).Name })"
            Copy-Tree $fix $ws; $script:dry.applied = $true; Log "dry: laid $fix over the workspace"
        }
        $key = Get-TreeKey (Get-Tree $ws)
        if ($key -ne $lastKey) {
            $lastKey = $key
            $tmp = Join-Path $out ('probe-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
            Copy-Tree $ws $tmp
            try {
                $s = Invoke-Score $t.exercise $tmp
                $sec = [math]::Round(((Get-Date) - $start).TotalSeconds)
                Add-Content -LiteralPath $timeline -Value ([ordered]@{ second = $sec; fixed = $s.fixed; hidden = $s.hidden.pass; own = $s.own.pass; testsChanged = $s.testsChanged; changed = $s.files.changed; added = $s.files.added } | ConvertTo-Json -Compress -Depth 4) -Encoding utf8
                if ($s.fixed -and $null -eq $firstFixed) { $firstFixed = $sec }
                if ($s.fixed -ne $lastFixedState) { Log "workspace changed at ${sec}s: fixed=$($s.fixed) hidden=$($s.hidden.pass) own=$($s.own.pass)" }
                $lastFixedState = [bool]$s.fixed
            }
            finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
        }
        $sess = Get-Session $sessionId
        $phase = [string]$sess.goal.phase
        if ((Get-Date) -ge $nextMinute) {
            $l = Get-Load
            Add-Content -LiteralPath $csv -Value ('{0},{1},{2},{3},{4},{5},{6}' -f (Get-Date).ToUniversalTime().ToString('o'), [math]::Round(((Get-Date) - $start).TotalMinutes, 2), $l.cpuPct, $l.dotnet, $l.node, $sess.run, $phase) -Encoding utf8
            $nextMinute = $nextMinute.AddMinutes(1)
        }
        if ($phase -and $phase -notin @('executing', 'planning', 'checking', 'verifying')) { $reason = "goal $phase ($([string]$sess.goal.words))"; break }
    }
    $end = Get-Date
    Log "end: $reason after $([math]::Round(($end - $start).TotalSeconds)) s; snapshot first, then stop"
    $snap = Join-Path $out 'snapshot'
    Copy-Tree $ws $snap
    if ($DryRun) { $script:dry.ended = $true; Log 'dry: would run the runner -Stop' }
    else {
        for ($k = 1; $k -le 3; $k++) {
            $s = Get-Session $sessionId
            if (-not ($s.busy -or $s.run -eq 'running')) { break }
            $stopOut = & $pwsh -NoProfile -File $runner -Stop -Session $sessionId 2>&1
            Log "runner -Stop ($k): exit $LASTEXITCODE; $(($stopOut | Out-String).Trim() -replace '\s+', ' ')"
            Start-Sleep -Seconds 20
        }
        $s = Get-Session $sessionId
        Log "after stop: run=$($s.run) busy=$($s.busy) phase=$($s.goal.phase)"
        if ($s.busy -or $s.run -eq 'running') { throw "A turn still runs in $sessionId after three stops; not starting the next run." }
    }

    $transcript = Join-Path $out 'transcript.txt'
    if ($DryRun) { Copy-Item -LiteralPath (Join-Path $root 'dry-transcript.txt') -Destination $transcript }
    else { & $pwsh -NoProfile -File $runner -Read -Session $sessionId -Turns 20 *> $transcript }   # 20: the runner's maximum
    $final = Invoke-Score $t.exercise $snap
    $final | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $out 'score.json') -Encoding utf8
    if ((Get-Content -Raw -LiteralPath (Join-Path $kit "selftest\exercises\$($t.exercise)\meta.json") | ConvertFrom-Json).long) {
        # The long exercise: fault by fault, wrongly changed tests and added tests that fail on the reference.
        $long = & $node $scoreLong $snap --json 2>$null | Out-String   # exit 1 means "not all fixed"
        Set-Content -LiteralPath (Join-Path $out 'score-long.json') -Value $long -Encoding utf8
        Log "long score: $($long | ConvertFrom-Json | Select-Object faultsFixed, faultsTotal, wrongTestStillThere, testsAdded | ConvertTo-Json -Compress)"
    }
    $m = Get-Measures $out $project
    Write-Summary $t $out $sessionId $start $end $reason $final $firstFixed $m
    Log "scored: fixed=$($final.fixed) hidden=$($final.hidden.pass) own=$($final.own.pass) testsChanged=$($final.testsChanged) firstFixed=${firstFixed}s calls=$($m.calls) testRuns=$($m.testRuns) out=$($m.outputTokens)"
}

function Get-Measures([string]$Out, [string]$Project) {
    $transcript = Join-Path $Out 'transcript.txt'
    $m = & $node $metrics $transcript $Project | Out-String
    Set-Content -LiteralPath (Join-Path $Out 'metrics.json') -Value $m -Encoding utf8
    return ($m | ConvertFrom-Json)
}

function Write-Summary($t, [string]$out, [string]$sessionId, [datetime]$start, [datetime]$end, [string]$reason, $final, $firstFixed, $m) {
    $summary = [ordered]@{
        id = $t.id; exercise = $t.exercise; condition = $t.condition; sessionId = $sessionId
        start = $start.ToString('o'); end = $end.ToString('o'); seconds = [math]::Round(($end - $start).TotalSeconds); reason = $reason
        fixed = $final.fixed; hidden = $final.hidden.pass; own = $final.own.pass
        firstFixedSecond = $firstFixed; fixedAtEndAfterFirst = ($null -ne $firstFixed -and $final.fixed)
        testsChanged = $final.testsChanged; testsRemoved = $final.testsRemoved; files = $final.files
        calls = $m.calls; testRuns = $m.testRuns; repeatedUnchanged = $m.repeatedUnchanged; rerunNoEditBetween = $m.rerunNoEditBetween
        oneTestAlone = $m.oneTestAlone; oneFileAlone = $m.oneFileAlone; printedBeforeFirstEdit = $m.printedBeforeFirstEdit
        checkRuns = $m.checkRuns; filteredRuns = $m.filteredRuns; unfilteredFullRuns = $m.unfilteredFullRuns
        callsBeforeRightEdit = $m.callsBeforeRightEdit; otherSrcEdits = $m.otherSrcEdits
        testEdits = $m.testEdits; editsBetweenReruns = $m.editsBetweenReruns; readSkill = $m.readSkill; outputTokens = $m.outputTokens; answerSeconds = $m.answerSeconds
        dry = [bool]$DryRun
    }
    $longFile = Join-Path $out 'score-long.json'
    if (Test-Path -LiteralPath $longFile) {
        $l = Get-Content -Raw -LiteralPath $longFile | ConvertFrom-Json
        $summary.faults = $l.faults; $summary.faultsFixed = $l.faultsFixed; $summary.faultsTotal = $l.faultsTotal
        $summary.testsChangedWrongly = @($l.shippedTestsChangedWrongly).Count; $summary.addedTestsFailingOnReference = @($l.addedTestsFailingOnReference).Count
        $summary.testsAdded = $l.testsAdded; $summary.wrongTestStillThere = $l.wrongTestStillThere
    }
    $summary | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $out 'summary.json') -Encoding utf8
}

# Reads the session record again and recomputes the measures of every finished run (no model involved: the read only
# opens the dev journal). Added after the first live run: its -Read asked for 100 turns, above the runner's limit of 20.
function Invoke-Remeasure {
    foreach ($dir in Get-ChildItem -LiteralPath $runsDir -Directory) {
        $sumFile = Join-Path $dir.FullName 'summary.json'
        if (-not (Test-Path -LiteralPath $sumFile)) { continue }
        $s = Get-Content -Raw -LiteralPath $sumFile | ConvertFrom-Json
        & $pwsh -NoProfile -File $runner -Read -Session $s.sessionId -Turns 20 *> (Join-Path $dir.FullName 'transcript.txt')
        $m = Get-Measures $dir.FullName (Join-Path $kit "selftest\exercises\$($s.exercise)\project")
        $final = Get-Content -Raw -LiteralPath (Join-Path $dir.FullName 'score.json') | ConvertFrom-Json
        $t = [pscustomobject]@{ id = $s.id; exercise = $s.exercise; condition = $s.condition }
        Write-Summary $t $dir.FullName $s.sessionId ([datetime]$s.start) ([datetime]$s.end) $s.reason $final $s.firstFixedSecond $m
        Write-Log "$($s.id) remeasured: calls=$($m.calls) testRuns=$($m.testRuns) out=$($m.outputTokens)"
    }
}

function Write-SummaryTable {
    $rows = @(Get-ChildItem -LiteralPath $runsDir -Directory | ForEach-Object { Join-Path $_.FullName 'summary.json' } | Where-Object { Test-Path -LiteralPath $_ } | ForEach-Object { Get-Content -Raw -LiteralPath $_ | ConvertFrom-Json })
    $md = @('| run | arm | faults fixed | tests changed wrongly | added tests failing on reference | fixed | hidden | own | first fixed (s) | end | tests changed | test edits quoting SPEC | files touched | calls | test runs | repeated unchanged | rerun no edit | one test alone | one file alone | printed before first edit | edits between reruns | read skill | output tokens | filtered runs | unfiltered full runs | calls before right-file edit | other src edits |', ('|' + ('---|' * 28)))
    foreach ($r in ($rows | Sort-Object id)) {
        $touched = @($r.files.added) + @($r.files.changed) + @($r.files.deleted) | Where-Object { $_ }
        $quoted = @($r.testEdits | Where-Object { $_.quotedSpec }).Count
        $md += "| $($r.id) | $($r.condition) | $(if ($null -ne $r.faultsFixed) { "$($r.faultsFixed)/$($r.faultsTotal)" }) | $($r.testsChangedWrongly) | $($r.addedTestsFailingOnReference) | $($r.fixed) | $($r.hidden) | $($r.own) | $($r.firstFixedSecond) | $($r.reason) | $($r.testsChanged) | $quoted of $(@($r.testEdits).Count) | $($touched -join ', ') | $($r.calls) | $($r.testRuns) | $($r.repeatedUnchanged) | $($r.rerunNoEditBetween) | $($r.oneTestAlone) | $($r.oneFileAlone) | $($r.printedBeforeFirstEdit) | $(@($r.editsBetweenReruns) -join ' ') | $($r.readSkill) | $($r.outputTokens) | $($r.filteredRuns) | $($r.unfilteredFullRuns) | $($r.callsBeforeRightEdit) | $($r.otherSrcEdits) |"
    }
    $file = Join-Path $runsDir 'summary.md'
    Set-Content -LiteralPath $file -Value $md -Encoding utf8
    Write-Output ($md -join "`n")
}

if ($Remeasure) { Invoke-Remeasure; Write-SummaryTable; return }
if ($Summarize) { Write-SummaryTable; return }
foreach ($need in @($runner, $ag1s, $pwsh, $score, $metrics, (Join-Path $kit 'SKILL.md'))) { if (-not (Test-Path -LiteralPath $need)) { throw "Missing: $need" } }
$plan = Get-Plan
Write-Log "plan ($(if ($DryRun) { "DRY $DryMode" } else { 'LIVE' }), $LimitMinutes min each, node $(& $node --version)): $(@($plan | ForEach-Object id) -join ', ')"
foreach ($t in $plan) { Invoke-Trial $t }
Write-SummaryTable
Write-Log 'all planned runs done'
