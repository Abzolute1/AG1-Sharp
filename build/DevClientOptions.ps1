# What the ag1s of the active dev payload knows, asked of the client itself (2026-12-11), so that the runner passes an option only to a
# client that has it: trials run all night through this script on whatever payload is active, and a payload older than the script
# must still start its goals. Dot-sourced by Invoke-DevSupervisedRun.ps1; Test-DevClientOptions.ps1 checks it against stand-ins.
# It also builds the arguments of the runner's answers to a plan (Get-DevPlanAnswerArguments).

function Test-DevClientRunOption {
    # True when '<client> run --help' lists $Option as an option of its own: a line of the help that begins with it, after spaces,
    # followed by a space, a comma or the line's end. 'run --help' starts no Host and changes nothing. A client that cannot be run
    # or prints no such line is taken not to know it.
    param([Parameter(Mandatory)][string]$Client, [Parameter(Mandatory)][string]$Option)
    try {
        $help = @(& $Client run --help 2>&1 | ForEach-Object { "$_" })
    } catch {
        return $false
    }
    $pattern = '^\s+' + [regex]::Escape($Option) + '(\s|,|$)'
    return [bool]($help | Where-Object { $_ -cmatch $pattern } | Select-Object -First 1)
}

function Get-DevPlanOfferArguments {
    # The arguments 'ag1s run' is given for the offer to plan a large goal first, and a line to say when -PlanOffer cannot be
    # honoured. Without -PlanOffer, a client that knows --no-plan-offer is given it, so a large goal starts as given; an older
    # client has no offer, so its goal starts as it always did. With -PlanOffer nothing is passed; on an older client that is
    # said in one line, and the run goes on.
    param([Parameter(Mandatory)][string]$Client, [switch]$PlanOffer)
    $knows = Test-DevClientRunOption -Client $Client -Option '--no-plan-offer'
    if ($PlanOffer) {
        $note = if ($knows) { $null } else { "-PlanOffer: this payload's ag1s cannot offer to plan a goal first; the goal starts as given." }
        return [pscustomobject]@{ Arguments = @(); Note = $note }
    }
    return [pscustomobject]@{ Arguments = @(if ($knows) { '--no-plan-offer' }); Note = $null }
}

function Get-DevPlanAnswerArguments {
    # The arguments of 'ag1s plan show|accept|reject' for the runner's -PlanShow, -AcceptPlan and -RejectPlan (2026-12-11). A plan
    # a goal puts to the owner is answered only on purpose: the client that follows the turn never answers it, and the runner's
    # AG1S_DEV_HEADLESS_AUTO_APPROVE grants host-control questions only, never a plan. The supervisor reads the plan with show,
    # which writes every step and the digest, and answers with that digest, so the answer is for the plan that was read. Anything
    # malformed is refused here, before the client is run.
    param(
        [Parameter(Mandatory)][ValidateSet('show', 'accept', 'reject')][string]$Answer,
        [Parameter(Mandatory)][string]$Session,
        [string]$Digest = '',
        [string]$Reason = '',
        [int]$WaitSeconds = 0)
    if ($Session -cnotmatch '^ses_[0-9a-f]{32}$') { throw "-Session '$Session' is not a session id (ses_ and 32 hex digits)." }
    if ($Answer -eq 'show') {
        if ($Digest -or $Reason) { throw '-PlanShow takes no -Digest or -Reason: it reads the plan, and the digest it writes is what -AcceptPlan or -RejectPlan is given.' }
        if ($WaitSeconds -lt 0 -or $WaitSeconds -gt 3600) { throw '-WaitSeconds is 0 to 3600.' }
        return @('plan', 'show', $Session, '--wait', "$WaitSeconds")
    }
    if ($Digest -cnotmatch '^[0-9a-f]{6,64}$') { throw "-Digest '$Digest' is not the start of a plan's digest: at least 6 lowercase hexadecimal digits, as -PlanShow writes it." }
    if ($Answer -eq 'accept') {
        if ($Reason) { throw '-Reason goes with -RejectPlan only: the model is told why its plan was rejected.' }
        return @('plan', 'accept', $Session, $Digest)
    }
    if ($Reason.Length -gt 500) { throw "-Reason is at most 500 characters; this one has $($Reason.Length)." }
    return @('plan', 'reject', $Session, $Digest) + $(if ($Reason) { @('--reason', $Reason) } else { @() })
}
