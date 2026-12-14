using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// Asks the user about one action and turns a yes into a ticket (design spec §7.3.3 steps 2b and 3, SI-08).
/// An approval is good for the action that was shown, once, before it expires, and only while the workspace and
/// the policy are what they were when it was asked for. Every one of those is checked twice: here on the
/// approval object, and by the journal when the consumption is appended.
/// </summary>
internal sealed class ApprovalFlow
{
    private readonly ExecutionScope _scope;

    public ApprovalFlow(ExecutionScope scope) => _scope = scope;

    private SessionRecord Record => _scope.Record;

    /// <summary>Returns the ticket when the user approved in time; null when the operation ended without running.</summary>
    public async Task<AuthorityTicket?> RequestAsync(OperationRecord operation, OperationRequest request, AskReason reason, CancellationToken cancellationToken)
    {
        // A policy that committed during the turn is taken in before anything is bound to the one before it
        // (revision 19, S-P3-24).
        if (_scope.Watch.Current is { } changed && changed.Revision != Record.PolicyRevision)
        {
            await _scope.Journal.AppendAsync(new SessionPolicyChanged(changed.Revision)).ConfigureAwait(false);
        }

        if (await AskAsync(operation, request, reason, cancellationToken).ConfigureAwait(false) is not { } asked)
        {
            return null;
        }

        (ApprovalId approvalId, ApprovalBinding binding, ApprovalView view, PolicyWatch.Waiter waiter, ApprovalAnswer? answer) = asked;
        _scope.Watch.Done(waiter);
        if (cancellationToken.IsCancellationRequested)
        {
            await _scope.Journal.AppendAsync(new ApprovalVoided(approvalId, VoidReason.OperationCancelled), new OpCancelled(operation.Id, EffectCertainty.None)).ConfigureAwait(false);
            return null;
        }

        if (answer is null)
        {
            await _scope.Journal.AppendAsync(new ApprovalExpired(approvalId), new OpExpired(operation.Id)).ConfigureAwait(false);
            return null;
        }

        // The answer must be for exactly what was shown: this approval and this action's digest (§7.10 rule 6). Under the owner's
        // "Approval cards: Full" an approval must show that every field was displayed in full (rule 1, SI-09; revision 19, S-P3-42). On
        // 2026-12-13 the owner chose to approve from the small card, their default "Approval cards: Small" (KernelOptions.SmallApprovals,
        // fixed in the view when the question was asked): the answer must then account truthfully for what it showed, fields of this
        // question only, each at most once, possibly none (ApprovalField.Accepted), and approval.granted records that it came from the
        // small card. The digest binding, what each answer covers, the time limit and who may answer are as before.
        bool forThisAction = answer.ApprovalId == approvalId && answer.ActionDigest == operation.ActionDigest;
        bool shownInFull = ApprovalField.Accepted(view.Fields, answer.Displayed, view.Small);
        if (answer.Decision != ApprovalDecision.Approve || !forThisAction || !shownInFull)
        {
            // A denial from a client with nobody at it is recorded as that (2026-12-11): the model is never told a user said no when none did.
            string denial = answer.Decision != ApprovalDecision.Approve ? answer.Unattended ? Reasons.Unattended : Reasons.UserDenied
                : !forThisAction ? Reasons.AnswerDigestMismatch : Reasons.NotFullyDisplayed;
            if (forThisAction && answer.Decision != ApprovalDecision.Approve && answer.Reason is { Length: > 0 } said)
            {
                _scope.OwnerSaid[operation.Id] = said;
            }

            await _scope.Journal.AppendAsync(new ApprovalDenied(approvalId), new OpDenied(operation.Id, denial)).ConfigureAwait(false);
            return null;
        }

        // A yes to running a command with full rights, or to a network tool's new site, may cover the rest of the session (2026-12-03); no
        // other question can.
        string? site = reason == AskReason.NewNetworkOrigin && request.Origins is [{ } only] ? only : null;
        bool forSession = answer.ForSession && (reason == AskReason.FullRights || site is not null);
        bool small = ApprovalField.FromSmallCard(view.Fields, answer.Displayed);
        return await GrantAndConsumeAsync(operation, approvalId, binding, forSession, forSession ? site : null, small).ConfigureAwait(false);
    }

    /// <summary>
    /// Asks the user about the operation: the approval requested and shown, until it is answered, expires or is withdrawn; null when the policy
    /// changed while it was shown and the operation was voided with its approval.
    /// </summary>
    private async Task<(ApprovalId Id, ApprovalBinding Binding, ApprovalView View, PolicyWatch.Waiter Waiter, ApprovalAnswer? Answer)?> AskAsync(
        OperationRecord operation, OperationRequest request, AskReason reason, CancellationToken cancellationToken)
    {
        bool first = true;
        while (true)
        {
            ApprovalId approvalId = ApprovalId.New(_scope.Ports.Ids);
            var binding = new ApprovalBinding(operation.ActionDigest, Record.WorkspaceMutationSeq, Record.PolicyRevision);
            DateTimeOffset expires = _scope.Ports.Time.GetUtcNow() + ApprovalMachine.RequestTimeToLive;
            var requested = new ApprovalRequested(approvalId, operation.Id, operation.ActionDigest, binding.WorkspaceMutationSeq, binding.PolicyRevision);
            await _scope.Journal.AppendAsync(first ? [new OpApprovalRequired(operation.Id), requested] : [requested]).ConfigureAwait(false);
            first = false;

            var view = new ApprovalView(approvalId, operation.ActionDigest, request.Entry.Name, request.Tier, request.Effect, request.Describe(), [reason], expires, Record.Tainted)
            {
                TaintSources = Record.TaintSources,
                Small = _scope.Options.SmallApprovals?.Invoke() == true,
            };
            PolicyWatch.Waiter waiter = _scope.Watch.Wait(binding.PolicyRevision);
            (ApprovalAnswer? answer, PolicyDocument? changedWhileShown) = await PresentAsync(view, waiter, cancellationToken).ConfigureAwait(false);
            if (changedWhileShown is null || cancellationToken.IsCancellationRequested)
            {
                return (approvalId, binding, view, waiter, answer);
            }

            // The policy changed while the question was shown: it is withdrawn, and in one batch the session takes the new revision in
            // and the approval is voided (§7.6; revision 19, S-P3-24). A plan grants nothing and the access mode does not change what it
            // says, so a submitted plan is put to the owner again under the new policy and keeps waiting for their answer (2026-12-12);
            // any other operation is voided with its approval.
            bool again = request.Plan is not null;
            await _scope.Journal.AppendAsync(
                again
                    ? [new SessionPolicyChanged(changedWhileShown.Revision), new ApprovalVoided(approvalId, VoidReason.PolicyChanged)]
                    : [new SessionPolicyChanged(changedWhileShown.Revision), new ApprovalVoided(approvalId, VoidReason.PolicyChanged), new OpVoided(operation.Id, VoidReason.PolicyChanged)]).ConfigureAwait(false);
            waiter.Voided.TrySetResult(1);
            if (!again)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Shows the action until it is answered, withdrawn, its request expires or the policy changes. No answer
    /// means it expired or was withdrawn; a policy means the policy changed while it was shown.
    /// </summary>
    private async Task<(ApprovalAnswer? Answer, PolicyDocument? Changed)> PresentAsync(ApprovalView view, PolicyWatch.Waiter waiter, CancellationToken cancellationToken)
    {
        using var showing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            // The timer starts before the question is shown, so no presenter can hold a request past its time.
            Task expiry = Task.Delay(ApprovalMachine.RequestTimeToLive, _scope.Ports.Time, showing.Token);
            Task<ApprovalAnswer> answer = _scope.Presenter.PresentAsync(view, showing.Token).AsTask();
            Task first = await Task.WhenAny(answer, expiry, waiter.Changed.Task).ConfigureAwait(false);
            if (first != answer)
            {
                _scope.Presenter.Withdrawing(view.ApprovalId, first == expiry ? "expired" : "policyChanged");
            }

            await showing.CancelAsync().ConfigureAwait(false);
            if (first == waiter.Changed.Task)
            {
                // The voiding is journaled without waiting for the presenter to let go of the question; whatever it
                // ends with is observed and dropped (revision 19, S-P3-24).
                _ = answer.ContinueWith(static ended => ended.Exception, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return (null, await waiter.Changed.Task.ConfigureAwait(false));
            }

            ApprovalAnswer given = await answer.ConfigureAwait(false);
            return first == answer ? (given, null) : (null, first == expiry ? null : await waiter.Changed.Task.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // The question was withdrawn: by the expiry above, by a policy change, or because the turn is being cancelled.
            return (null, !cancellationToken.IsCancellationRequested && waiter.Changed.Task.IsCompleted ? await waiter.Changed.Task.ConfigureAwait(false) : null);
        }
        catch (Exception faulted) when (!Turns.Unexpected.IsFatal(faulted))
        {
            // A presenter that failed gave no answer: the question ends as one nobody answered, and the action does not
            // run (audit 2026-12-02 K2). The turn goes on.
            return (null, null);
        }
        finally
        {
            // Stops the timer on every way out, including a presenter that fails.
            await showing.CancelAsync().ConfigureAwait(false);
        }
    }

    private async Task<AuthorityTicket?> GrantAndConsumeAsync(OperationRecord operation, ApprovalId approvalId, ApprovalBinding binding, bool forSession, string? site, bool small)
    {
        try
        {
            // Whatever else was written to the session while the user was deciding is taken in first.
            await _scope.Journal.RefreshAsync().ConfigureAwait(false);
            await _scope.Journal.AppendAsync(new ApprovalGranted(approvalId, forSession ? true : null, site, small ? true : null)).ConfigureAwait(false);
            DateTimeOffset granted = _scope.Ports.Time.GetUtcNow();
            long stamp = _scope.Ports.Time.GetTimestamp();
            ApprovalGrant grant = ApprovalGrant.Grant(approvalId, operation.Id, _scope.Journal.Epoch, binding, granted, granted + ApprovalMachine.GrantTimeToLive);
            var current = new ApprovalBinding(operation.ActionDigest, Record.WorkspaceMutationSeq, Record.PolicyRevision);
            // Judged on the monotonic clock in this process (audit 2026-12-02 K10).
            grant.Consume(_scope.Journal.Epoch, current, Tickets.Now(_scope.Ports.Time, granted, stamp));
            return await Tickets.IssueAsync(
                _scope,
                operation,
                new ApprovalConsumed(approvalId, operation.Id, operation.ActionDigest),
                new OpAuthorized(operation.Id, AuthorizationBasis.Approval, approvalId)).ConfigureAwait(false);
        }
        catch (AuthorityException refused)
        {
            await EndUnusedAsync(operation, approvalId, binding, refused.Code).ConfigureAwait(false);
            return null;
        }
    }

    /// <summary>Records why an approval that was given could not be used: it expired, or what it was given for has changed.</summary>
    private async Task EndUnusedAsync(OperationRecord operation, ApprovalId approvalId, ApprovalBinding binding, ErrorCode code)
    {
        if (code == ErrorCodes.ApprovalExpired)
        {
            await _scope.Journal.AppendAsync(new ApprovalExpired(approvalId), new OpExpired(operation.Id)).ConfigureAwait(false);
            return;
        }

        VoidReason reason = Record.WorkspaceMutationSeq != binding.WorkspaceMutationSeq ? VoidReason.WorkspaceMutated
            : Record.PolicyRevision != binding.PolicyRevision ? VoidReason.PolicyChanged
            : VoidReason.OperationCancelled;
        await _scope.Journal.AppendAsync(new ApprovalVoided(approvalId, reason), new OpVoided(operation.Id, reason)).ConfigureAwait(false);
    }
}
