#Requires -Version 7.0
# Checks DevClientOptions.ps1 against two stand-in clients that print the 'ag1s run --help' of a payload before and after
# --no-plan-offer: an old client gets no option; a new one gets --no-plan-offer; a new one with -PlanOffer gets none and no note; an old
# one with -PlanOffer gets none and a one-line note. Then the runner's answers to a plan (-PlanShow, -AcceptPlan, -RejectPlan): the
# 'ag1s plan' command each gives, the malformed ones refused, and the runner's parameter sets for them. Prints each case and exits 1
# when one is wrong.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'DevClientOptions.ps1')

$folder = Join-Path ([IO.Path]::GetTempPath()) ('ag1s-standin-' + [guid]::NewGuid().ToString('n'))
New-Item -ItemType Directory -Path $folder | Out-Null
try {
    $common = @(
        'Description:', '  Work in a folder: one turn for a prompt, or a chat at the console.', '', 'Options:',
        '  --plan-first             Plan the goal first: nothing can change the workspace until you accept a plan.',
        '  --accept-plan-by-rule    With --plan-first: accept the plan once it passes the harness''s checks.')
    $old = Join-Path $folder 'old.cmd'
    $new = Join-Path $folder 'new.cmd'
    Set-Content -LiteralPath $old -Encoding ascii -Value (@('@echo off') + ($common | ForEach-Object { if ($_) { "echo $($_ -replace '([&|<>^])', '^$1')" } else { 'echo.' } }))
    Set-Content -LiteralPath $new -Encoding ascii -Value (@('@echo off') + (($common + '  --no-plan-offer          Start a large goal as given, without first offering to plan it.') | ForEach-Object { if ($_) { "echo $($_ -replace '([&|<>^])', '^$1')" } else { 'echo.' } }))

    $cases = @(
        @{ Name = 'old client'; Client = $old; PlanOffer = $false; Arguments = ''; Note = $false },
        @{ Name = 'new client'; Client = $new; PlanOffer = $false; Arguments = '--no-plan-offer'; Note = $false },
        @{ Name = 'new client with -PlanOffer'; Client = $new; PlanOffer = $true; Arguments = ''; Note = $false },
        @{ Name = 'old client with -PlanOffer'; Client = $old; PlanOffer = $true; Arguments = ''; Note = $true })
    $wrong = 0
    foreach ($case in $cases) {
        $got = Get-DevPlanOfferArguments -Client $case.Client -PlanOffer:$case.PlanOffer
        $arguments = $got.Arguments -join ' '
        $ok = $arguments -ceq $case.Arguments -and ([bool]$got.Note) -eq $case.Note
        if (-not $ok) { $wrong++ }
        $said = if ($got.Note) { " | note: $($got.Note)" } else { '' }
        Write-Host ("{0,-4} {1,-28} run gets: [{2}]{3}" -f $(if ($ok) { 'ok' } else { 'BAD' }), $case.Name, $arguments, $said)
    }
    if (Test-DevClientRunOption -Client (Join-Path $folder 'missing.exe') -Option '--no-plan-offer') { $wrong++; Write-Host 'BAD  a client that cannot be run was taken to know the option' }
    else { Write-Host 'ok   a client that cannot be run           is taken not to know it' }

    # The runner's answers to a plan (2026-12-11): each is the 'ag1s plan' command a supervisor would type, and a malformed one is
    # refused before any client runs.
    $session = 'ses_01a2640f620f74b1b01573e84736412c'
    $answers = @(
        @{ Name = 'show'; Call = @{ Answer = 'show'; Session = $session; WaitSeconds = 30 }; Expect = "plan show $session --wait 30" },
        @{ Name = 'accept'; Call = @{ Answer = 'accept'; Session = $session; Digest = '0ae090a056ba' }; Expect = "plan accept $session 0ae090a056ba" },
        @{ Name = 'reject with words'; Call = @{ Answer = 'reject'; Session = $session; Digest = '0ae090a056ba'; Reason = 'Split step 3 in two.' }; Expect = "plan reject $session 0ae090a056ba --reason|Split step 3 in two." },
        @{ Name = 'reject without words'; Call = @{ Answer = 'reject'; Session = $session; Digest = '0ae090' }; Expect = "plan reject $session 0ae090" },
        @{ Name = 'not a session id'; Call = @{ Answer = 'show'; Session = 'ses_123' }; Expect = $null },
        @{ Name = 'digest too short'; Call = @{ Answer = 'accept'; Session = $session; Digest = '0ae09' }; Expect = $null },
        @{ Name = 'digest not hexadecimal'; Call = @{ Answer = 'reject'; Session = $session; Digest = 'approve' }; Expect = $null },
        @{ Name = 'words with an acceptance'; Call = @{ Answer = 'accept'; Session = $session; Digest = '0ae090'; Reason = 'fine' }; Expect = $null },
        @{ Name = 'a digest with show'; Call = @{ Answer = 'show'; Session = $session; Digest = '0ae090' }; Expect = $null },
        @{ Name = 'words over 500 characters'; Call = @{ Answer = 'reject'; Session = $session; Digest = '0ae090'; Reason = ('x' * 501) }; Expect = $null })
    foreach ($case in $answers) {
        $call = $case.Call
        try {
            $got = Get-DevPlanAnswerArguments @call
            # Arguments that hold a space are shown joined with '|' so that one argument is told from two.
            $shown = (@($got | Select-Object -First 4) -join ' ') + $(if (@($got).Count -gt 4) { ' ' + (@($got | Select-Object -Skip 4) -join '|') } else { '' })
        } catch {
            $shown = $null
        }
        $ok = $shown -ceq $case.Expect
        if (-not $ok) { $wrong++ }
        Write-Host ("{0,-4} plan answer: {1,-26} gives: {2}" -f $(if ($ok) { 'ok' } else { 'BAD' }), $case.Name, $(if ($null -eq $shown) { '(refused)' } else { "ag1s $shown" }))
    }

    # The runner offers them as parameter sets of its own, each with the session it answers: read from the script, which is not run.
    $runner = Get-Command (Join-Path $PSScriptRoot 'Invoke-DevSupervisedRun.ps1')
    foreach ($set in @('plan-show', 'plan-accept', 'plan-reject')) {
        $found = $runner.ParameterSets | Where-Object { $_.Name -ceq $set } | Select-Object -First 1
        $mandatory = if ($found) { @($found.Parameters | Where-Object { $_.IsMandatory } | ForEach-Object { $_.Name } | Sort-Object) -join ',' } else { '' }
        $expected = switch ($set) { 'plan-show' { 'PlanShow,Session' } 'plan-accept' { 'AcceptPlan,Digest,Session' } default { 'Digest,RejectPlan,Session' } }
        $ok = $mandatory -ceq $expected
        if (-not $ok) { $wrong++ }
        Write-Host ("{0,-4} runner parameter set {1,-12} needs: {2}" -f $(if ($ok) { 'ok' } else { 'BAD' }), $set, $(if ($mandatory) { $mandatory } else { '(no such set)' }))
    }
    exit ([int]($wrong -gt 0))
} finally {
    Remove-Item -LiteralPath $folder -Recurse -Force
}
