#Requires -Version 7.0
# Frontend-design skill trials: each subject once without and once with the skill, strictly one run after another.
#
#   pwsh -NoProfile -File Run-FrontendTrials.ps1 -Freeze <worktree>\skills\frontend-design      # once: frozen copy
#   pwsh -NoProfile -File Run-FrontendTrials.ps1 -DryRun -LimitMinutes 1 -DryIgnoreGuards   # the logic, nothing started
#   pwsh -NoProfile -File Run-FrontendTrials.ps1                                            # the four live runs
#   pwsh -NoProfile -File Run-FrontendTrials.ps1 -Only fd-02-skill                          # one of them
#
# Protocol (fixed in advance, 2026-12-11):
#   * Subjects: 01 tool-library landing page, 02 habit tracker. The condition that goes first alternates
#     (01 plain first, 02 skill first), so machine drift does not line up with one condition.
#   * Workspace: C:\AG1-dev-workspaces\fd-<nn>-<plain|skill>, new and empty for each run. A skill run also gets
#     .skills\frontend-design\ (SKILL.md and starter\ only, never README.md or selftest\), taken from the frozen copy
#     in .\skill. In that SKILL.md, $ARGUMENTS becomes the subject's request and ${CLAUDE_SKILL_DIR} the folder's full
#     path, as the bundling mechanism would do.
#   * Request: the subject's text word for word in both runs; a skill run puts $SkillSentence in front. Same criterion.
#     Started through build\Invoke-DevSupervisedRun.ps1 (Strata, stock Node, the active payload, used, never changed).
#   * Clock: LimitMinutes (25) from the moment the runner has started the goal; a goal that leaves its working phases
#     earlier ends the run then. At the end: the workspace is copied first, then the turn is stopped via the runner.
#   * Guards before each run: /health answers (Strata, model loaded), no AG1 dev session has a turn running, no opencode
#     process. A failed guard is retried every 2 minutes for up to 20 minutes, then the driver stops and says so.
#   * While a run goes: every minute CPU percent, dotnet and node processes and the goal's phase are logged.
#   * Afterwards: the session record (runner -Read), then pictures of the snapshot's site\ at 375, 768 and 1280 in
#     dark and light (shoot.mjs, headless Edge, no network) in runs\<id>\pictures.
[CmdletBinding(PositionalBinding = $false)]
param(
    [ValidateRange(1, 120)][int]$LimitMinutes = 25,
    # 1: fd-01/fd-02 (done). 2: fd-03/fd-04, workspaces named -a and -b; which letter is the skill lives only in $Blind.
    [ValidateSet(1, 2)][int]$Round = 1,
    [string[]]$Only = @(),
    [switch]$DryRun,
    [switch]$DryIgnoreGuards,
    [ValidateRange(5, 600)][int]$GuardRetrySeconds = 120,
    [ValidateRange(0, 120)][int]$GuardWindowMinutes = 20,
    # Copy SKILL.md, starter\ and selftest\shoot.mjs from this skill folder into .\skill and stop.
    [string]$Freeze = ''
)
if ($DryIgnoreGuards -and -not $DryRun) { throw '-DryIgnoreGuards is for dry runs only.' }
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$repo = (Join-Path $env:USERPROFILE 'Documents\AG1-dev')
$kit = Join-Path $root $(if ($Round -eq 2) { 'skill-r2' } else { 'skill' })   # round 1's frozen copy stays as evidence
$runner = Join-Path $repo 'build\Invoke-DevSupervisedRun.ps1'
$ag1s = Join-Path $repo 'artifacts\install\payload\ag1s.exe'
$pwsh = (Join-Path $env:USERPROFILE '.cache\codex-runtimes\codex-primary-runtime\dependencies\native\powershell\pwsh.exe')
$node = (Get-Command node -ErrorAction Stop).Source
$shoot = Join-Path $kit 'shoot.mjs'
$runsDir = if ($DryRun) { Join-Path $root 'runs-dry' } else { Join-Path $root 'runs' }
$wsRoot = if ($DryRun) { Join-Path $root 'runs-dry\workspaces' } else { 'C:\AG1-dev-workspaces' }

$Subjects = [ordered]@{
    '01' = 'Build a landing page for the Elm Street Tool Library, a volunteer-run library where neighbours borrow drills, ladders, sanders and garden tools for free with a library card. The page should say what the library is, show some of the tools that can be borrowed, explain how borrowing works, give the opening hours and the address, and invite people to become members. Make it a static web page, site\index.html, that works when opened from disk, looks carefully made in both a dark and a light theme, and reads well on a phone and on a desktop.'
    '02' = 'Build a habit tracker as a static web page, site\index.html, that works when opened from disk. The user adds habits, ticks a habit off for today, sees the last seven days and the current streak of each habit, and can rename or delete a habit; the habits are kept in the browser''s localStorage. It should look carefully made in both a dark and a light theme and work on a phone and on a desktop.'
}
if ($Round -eq 2) {
    $Subjects = [ordered]@{
        '03' = 'Build a page for splitting the costs of a shared trip, as a static web page, site\index.html, that works when opened from disk. The user adds the people on the trip and the expenses: what it was, the amount, who paid, and which of the people share it. The user can change or delete an expense or a person, and sees how much each person is owed or owes, and a short list of payments that would settle everything. Everything is kept in the browser''s localStorage. It should look carefully made in both a dark and a light theme and work on a phone and on a desktop.'
        '04' = 'Build a page of kitchen timers, as a static web page, site\index.html, that works when opened from disk. The user adds a timer with a name and a duration in minutes and seconds, starts, pauses and resets it, can rename or delete it, and sees clearly which timers are running and which have finished. Timers are kept in the browser''s localStorage, so a running timer keeps counting after a reload. It should look carefully made in both a dark and a light theme and work on a phone and on a desktop.'
    }
}
# Round 2: the arm behind each letter. Runs go a then b, so the arm that goes first alternates between the subjects.
$Blind = @{ '03' = @{ a = 'plain'; b = 'skill' }; '04' = @{ a = 'skill'; b = 'plain' } }
$SkillSentence = 'First read .skills\frontend-design\SKILL.md and follow it while you work.'
$Criterion = 'site\index.html does what the request asks, works when opened from disk, and is sound in a dark and a light theme at phone and desktop widths.'

if ($Freeze) {
    $src = (Resolve-Path -LiteralPath $Freeze).ProviderPath
    if (Test-Path -LiteralPath $kit) { throw "$kit exists; remove it yourself before freezing again." }
    New-Item -ItemType Directory -Path $kit | Out-Null
    Copy-Item -LiteralPath (Join-Path $src 'SKILL.md') -Destination $kit
    Copy-Item -LiteralPath (Join-Path $src 'starter') -Destination $kit -Recurse
    Copy-Item -LiteralPath (Join-Path $src 'selftest\shoot.mjs') -Destination $kit
    $commit = (& git -C $src log -1 --format='%H %s' -- .) -join ' '
    $dirty = (& git -C $src status --porcelain -- .) -join '; '
    Set-Content -LiteralPath (Join-Path $kit 'FROZEN.txt') -Value "From $src at $(Get-Date -Format o)`nLast commit touching it: $commit`nUncommitted: $(if ($dirty) { $dirty } else { 'none' })" -Encoding utf8
    Write-Output "Frozen into $kit ($commit; uncommitted: $(if ($dirty) { $dirty } else { 'none' }))"
    return
}

New-Item -ItemType Directory -Force -Path $runsDir | Out-Null
$mainLog = Join-Path $runsDir 'driver.log'
function Write-Log([string]$Text) {
    $line = '{0:yyyy-MM-ddTHH:mm:ss.fffK} {1}' -f (Get-Date), $Text
    Add-Content -LiteralPath $mainLog -Value $line -Encoding utf8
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

$script:dry = @{ ended = $false }
function Get-Session([string]$Id) {
    if ($DryRun) {
        $phase = if ($script:dry.ended) { 'paused' } else { 'executing' }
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

function Copy-Tree([string]$From, [string]$To) {
    & robocopy.exe $From $To /E /COPY:DAT /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy $From $To failed ($LASTEXITCODE)" }
}

function Get-Plan {
    $plan = @(); $i = 0
    foreach ($nn in $Subjects.Keys) {
        if ($Round -eq 2) { foreach ($x in 'a', 'b') { $plan += [pscustomobject]@{ id = "fd-$nn-$x"; subject = $nn; condition = $Blind[$nn][$x] } }; continue }
        $order = if ($i % 2 -eq 0) { @('plain', 'skill') } else { @('skill', 'plain') }
        foreach ($c in $order) { $plan += [pscustomobject]@{ id = "fd-$nn-$c"; subject = $nn; condition = $c } }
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
    Wait-Guards $t.id
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $log = Join-Path $out 'run.log'
    $csv = Join-Path $out 'minutes.csv'
    function Log([string]$Text) { $line = '{0:yyyy-MM-ddTHH:mm:ss.fffK} {1}' -f (Get-Date), $Text; Add-Content -LiteralPath $log -Value $line -Encoding utf8; Write-Log "$($t.id) $Text" | Out-Null; Write-Output $line }

    $request = $Subjects[$t.subject]
    New-Item -ItemType Directory -Force -Path $ws | Out-Null
    if ($t.condition -eq 'skill') {
        $sk = Join-Path $ws '.skills\frontend-design'
        New-Item -ItemType Directory -Force -Path $sk | Out-Null
        Copy-Item -LiteralPath (Join-Path $kit 'starter') -Destination $sk -Recurse
        $text = [IO.File]::ReadAllText((Join-Path $kit 'SKILL.md')).Replace('$ARGUMENTS', $request).Replace('${CLAUDE_SKILL_DIR}', $sk)
        [IO.File]::WriteAllText((Join-Path $sk 'SKILL.md'), $text, [Text.UTF8Encoding]::new($false))
    }
    $goal = if ($t.condition -eq 'skill') { "$SkillSentence $request" } else { $request }
    Set-Content -LiteralPath (Join-Path $out 'goal.txt') -Value $goal -Encoding utf8
    Log "workspace $ws ($(@(Get-ChildItem -LiteralPath $ws -Recurse -File -Force).Count) files); goal: $goal"

    $lit = { param($s) "'" + $s.Replace("'", "''") + "'" }
    $startCmd = "& $(& $lit $runner) -Workspace $(& $lit $ws) -Goal $(& $lit $goal) -Criterion $(& $lit $Criterion) -ModelEngine strata -NodeRuntimeProfile 'stock'"
    $startFile = Join-Path $out 'start.ps1'
    Set-Content -LiteralPath $startFile -Value $startCmd -Encoding utf8
    $load0 = Get-Load
    if ($DryRun) {
        $sessionId = "dry-$($t.id)"; $script:dry.ended = $false
        Log "dry: would run $pwsh -NoProfile -ExecutionPolicy Bypass -File $startFile"
        New-Item -ItemType Directory -Force -Path (Join-Path $ws 'site') | Out-Null
        Set-Content -LiteralPath (Join-Path $ws 'site\index.html') -Value '<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Dry</title><body style="font:16px system-ui;padding:2rem">Dry run page.</body></html>' -Encoding utf8
    }
    else {
        $before = @(Get-Ag1Sessions | ForEach-Object sessionId)
        # Under load the runner's Strata check can refuse a start because /health answers late: retry a refused start
        # up to three times, 30 s apart, but only while no new session exists (a session means the goal did start).
        for ($try = 0; $try -le 3; $try++) {
            $startLog = Join-Path $out "start-$try.log"
            & $pwsh -NoProfile -ExecutionPolicy Bypass -File $startFile *> $startLog
            $rc = $LASTEXITCODE
            if ($rc -eq 0) { break }
            $made = @(Get-Ag1Sessions | Where-Object { $before -notcontains $_.sessionId })
            $tail = ((Get-Content -LiteralPath $startLog -Tail 3 -ErrorAction SilentlyContinue) -join ' ') -replace '\s+', ' '
            Log "start attempt $($try + 1) refused (exit $rc, new sessions $($made.Count)): $tail"
            if ($made.Count -gt 0 -or $try -eq 3) { throw "The runner failed ($rc) for $($t.id); see $startLog" }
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

    $nextMinute = $start.AddMinutes(1); $reason = $null
    while ($true) {
        $now = Get-Date
        if ($now -ge $deadline) { $reason = 'bell'; break }
        Start-Sleep -Milliseconds ([int][math]::Min(15000, ($deadline - $now).TotalMilliseconds))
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
    if ($DryRun) { $script:dry.ended = $true; Log 'dry: would run the runner -Stop and -Read' }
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
        & $pwsh -NoProfile -File $runner -Read -Session $sessionId -Turns 20 *> (Join-Path $out 'transcript.txt')   # 20: the runner's maximum
    }

    # Pictures of what was built. The model is idle by now; Edge runs headless with no network.
    $site = Join-Path $snap 'site'
    $pictures = Join-Path $out 'pictures'
    if (Test-Path -LiteralPath $site) {
        $shotOut = & $node $shoot --site $site --out $pictures 2>&1 | Out-String
        Set-Content -LiteralPath (Join-Path $out 'shoot.log') -Value $shotOut -Encoding utf8
        Log "pictures: $(@(Get-ChildItem -LiteralPath $pictures -Filter *.png -ErrorAction SilentlyContinue).Count) in $pictures"
    }
    else { Log 'no site\ folder in the snapshot; no pictures' }

    $files = @(Get-ChildItem -LiteralPath $snap -Recurse -File -Force | Where-Object { $_.FullName -notlike '*\.skills\*' } | ForEach-Object { $_.FullName.Substring($snap.Length + 1) })
    [ordered]@{
        id = $t.id; subject = $t.subject; condition = $t.condition; sessionId = $sessionId
        start = $start.ToString('o'); end = $end.ToString('o'); seconds = [math]::Round(($end - $start).TotalSeconds); reason = $reason
        indexHtml = (Test-Path -LiteralPath (Join-Path $site 'index.html')); files = $files; dry = [bool]$DryRun
    } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $out 'summary.json') -Encoding utf8
    Log "done: index.html=$(Test-Path -LiteralPath (Join-Path $site 'index.html')) files=$($files.Count)"
}

foreach ($need in @($runner, $ag1s, $pwsh, $shoot, (Join-Path $kit 'SKILL.md'), (Join-Path $kit 'starter\look.html'))) { if (-not (Test-Path -LiteralPath $need)) { throw "Missing: $need (freeze the skill first with -Freeze <skills\frontend-design>)" } }
$plan = Get-Plan
Write-Log "round $Round plan ($(if ($DryRun) { 'DRY' } else { 'LIVE' }), $LimitMinutes min each, node $(& $node --version)): $(@($plan | ForEach-Object id) -join ', ')"
foreach ($t in $plan) { Invoke-Trial $t }
Write-Log 'all planned runs done'
