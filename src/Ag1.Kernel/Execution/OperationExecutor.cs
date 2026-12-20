using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// The only way a tool runs (design spec §7.3.3, §7.1 CO-8, SI-12), and the only caller of the tool host.
/// Each step is journaled before the next is taken: the proposal before the policy decision, the consumed
/// ticket and the start before the request leaves, the outcome before the model hears of it. An operation that
/// was started and whose outcome did not arrive is recorded as interrupted and is never run again.
/// </summary>
internal sealed class OperationExecutor
{
    /// <summary>The source class of content that may have come from outside the workspace (§7.9).</summary>
    public const string OutsideWorkspaceSource = "file:outside-workspace";

    private readonly ExecutionScope _scope;
    private readonly ApprovalFlow _approvals;

    public OperationExecutor(ExecutionScope scope)
    {
        _scope = scope;
        _approvals = new ApprovalFlow(scope);
    }

    /// <summary>Whether an action was denied only because nobody was there to be asked.</summary>
    public bool BlockedOnApproval { get; private set; }

    private SessionRecord Record => _scope.Record;

    /// <summary>Takes one operation through the five steps and returns its record in a terminal state.</summary>
    public async Task<OperationRecord> RunAsync(OperationRequest request, CancellationToken cancellationToken)
    {
        Sha256Digest argsDigest = ActionDigests.ComputeArgsDigest(request.Entry.Name, request.ArgsCanonical.Span);
        Sha256Digest key = ActionDigests.ComputeIdempotencyKey(Record.SessionId, _scope.TurnId, request.CallId, argsDigest);
        if (Record.FindByKey(key) is { } known)
        {
            // The same call of the same turn was proposed before: it has its outcome, and that outcome stands.
            return known;
        }

        OperationId id = OperationId.New(_scope.Ports.Ids);
        var action = new ActionDescriptor(request.Entry.Name, argsDigest, request.Tier, Record.WorkspaceId, Record.WorkspaceMutationSeq, Record.PolicyRevision, Record.SessionId, id)
        {
            CommandDigest = request.CommandDigest,
        };
        // Under a goal the proposal names its tier, which the journal checks while the goal is planned (schema 6, D1;
        // plan revision 43, G3). Without a goal it is left out, as it always was.
        await _scope.Journal.AppendAsync(new OpProposed(id, request.Kind, key, ActionDigests.ComputeActionDigest(action)) { Tier = Record.ActiveGoal is not null || request.Kind is "job" or "shell" ? request.Tier : null }).ConfigureAwait(false);
        OperationRecord operation = Record.Operation(id);
        if (request.AfterProposed is { } proposed)
        {
            await proposed(operation).ConfigureAwait(false);
        }

        AuthorityTicket? ticket = await AuthorizeAsync(operation, request, cancellationToken).ConfigureAwait(false);
        if (ticket is not null)
        {
            await StartAsync(operation, ticket, request, argsDigest, cancellationToken).ConfigureAwait(false);
        }

        return operation;
    }

    /// <summary>
    /// The policy's decision: the admitted policy's, or, once a policy committed after the turn was admitted, the
    /// stricter of the two (Deny over Ask over Allow): a tightening counts at once, a loosening from the next turn
    /// (revision 19, S-P3-24).
    /// </summary>
    private PolicyDecision Decide(ActionFacts facts)
    {
        PolicyDecision admitted = PolicyEngine.Decide(StateOf(_scope.Policy), facts);
        if (_scope.Watch.Current is not { } current)
        {
            return admitted;
        }

        PolicyDecision now = PolicyEngine.Decide(StateOf(current), facts);
        return Strictness(now) > Strictness(admitted) ? now : admitted;
    }

    /// <summary>The structured facts the policy decides from.</summary>
    private ActionFacts FactsOf(OperationRequest request) => new(
        request.Kind, request.Effect, request.Tier, request.Egress ?? request.Entry.Egress, request.DurableState ?? request.Entry.DurableState, _scope.PolicyPhase, !Goals.BudgetBatches.IsModelCall(request.Kind) || Goals.BudgetLedger.ClassOf(request.Entry.Name) == BudgetClass.Verification, SiteAllowed(request), request.RuleArguments, request.McpGrant?.Facts, request.ExternalWrite, Protected(request), LongWebPayload(request), request.GitHub, request.PlanByRule);

    /// <summary>
    /// Whether the call may reach the origins its arguments name without the policy's egress list: an approval was given for them,
    /// or the access level opens them by itself (<see cref="AccessLevels.OpensOrigins"/>) under the turn's policy and the
    /// policy as it is now. Without this, Standard's unasked web search was refused by the Host's egress (2026-12-03).
    /// </summary>
    private bool OriginsOpened(OperationRecord operation, OperationRequest request)
    {
        if (operation.Basis == AuthorizationBasis.Approval)
        {
            return true;
        }

        ActionFacts facts = FactsOf(request);
        return operation.Basis == AuthorizationBasis.Policy
            && AccessLevels.OpensOrigins(StateOf(_scope.Policy), facts)
            && (_scope.Watch.Current is not { } current || AccessLevels.OpensOrigins(StateOf(current), facts));
    }

    private PolicyState StateOf(PolicyDocument policy) =>
        new(_scope.ModeUnder(policy), Record.Tainted, _scope.Presenter.IsAttached, Goals.BudgetGate.OnlyVerificationRemains(Record, _scope.Ports.Time), policy.Rules, Record.FullRightsAllowed);

    /// <summary>Whether a web call carries a long query or URL (2026-12-03): measured here, the policy reads the flag.</summary>
    private static bool LongWebPayload(OperationRequest request) =>
        AccessLevels.IsWebTool(request.Entry.Name)
        && AccessLevels.IsLongWebPayload(request.Entry.Name, request.RuleArguments.GetValueOrDefault(string.Equals(request.Entry.Name, AccessLevels.WebSearchTool, StringComparison.Ordinal) ? "query" : "url"));

    /// <summary>Whether every origin the call can reach is a site the user allowed for the session (2026-12-03; audit K7).</summary>
    private bool SiteAllowed(OperationRequest request) => request.Origins is { Count: > 0 } origins && origins.All(Record.AllowedSites.Contains);

    /// <summary>Whether a write or edit names a protected file (2026-12-03): the path is matched here, and the policy reads the flag.</summary>
    private static bool Protected(OperationRequest request) =>
        request.Effect == ToolEffect.WriteWorkspace && request.RuleArguments.TryGetValue("path", out string? path) && AccessLevels.IsProtected(path);

    private static int Strictness(PolicyDecision decision) => decision switch
    {
        PolicyDecision.Deny => 2,
        PolicyDecision.Ask => 1,
        _ => 0,
    };

    /// <summary>Step 2: the policy decides from structured facts alone; it never sees an argument's text (SI-03).</summary>
    private async Task<AuthorityTicket?> AuthorizeAsync(OperationRecord operation, OperationRequest request, CancellationToken cancellationToken)
    {
        if (!_scope.Environment.Tiers.Contains(request.Tier))
        {
            await _scope.Journal.AppendAsync(new OpDenied(operation.Id, Reasons.TierUnavailable)).ConfigureAwait(false);
            return null;
        }

        switch (Decide(FactsOf(request)))
        {
            case PolicyDecision.Deny denied:
                BlockedOnApproval |= denied.Reason == DenyReason.Headless;
                await _scope.Journal.AppendAsync(new OpDenied(operation.Id, denied.Reason.ToString())).ConfigureAwait(false);
                return null;
            case PolicyDecision.Ask ask:
                return await _approvals.RequestAsync(operation, request, ask.Reason, cancellationToken).ConfigureAwait(false);
            default:
                return await Tickets.IssueAsync(_scope, operation, new OpAuthorized(operation.Id, AuthorizationBasis.Policy)).ConfigureAwait(false);
        }
    }

    /// <summary>Step 4: the ticket is consumed and the start recorded, durably, before anything is sent.</summary>
    private async Task StartAsync(OperationRecord operation, AuthorityTicket ticket, OperationRequest request, Sha256Digest argsDigest, CancellationToken cancellationToken)
    {
        TicketId ticketId = ticket.Id;
        try
        {
            // The ticket's life is measured on the monotonic clock in this process (audit 2026-12-02 K10).
            ticket.Consume(_scope.Journal.Epoch, operation.ActionDigest, _scope.TicketNow(ticket));
            await _scope.Journal.AppendAsync(
                new TicketConsumed(ticketId, operation.Id, operation.ActionDigest),
                new OpStarted(operation.Id, ticketId, request.TargetBefore, request.TargetIntended)).ConfigureAwait(false);
        }
        catch (AuthorityException rejected)
        {
            _scope.Options.OfflineTrace?.Invoke(rejected);
            // The authority lapsed before it was used. Nothing was sent, so nothing happened.
            await _scope.Journal.AppendAsync(new TicketVoided(ticketId, VoidReason.OperationCancelled), new OpCancelled(operation.Id, EffectCertainty.None)).ConfigureAwait(false);
            return;
        }

        if (request.Refusal is { } refusal)
        {
            // Found before the call was proposed: it runs nothing, and the refusal is its result (plan revision 41, R7).
            // Checked first, so that the refusal of a Kernel tool's call is never run as the call.
            await new KernelToolRun(_scope).FailAsync(operation, request, refusal).ConfigureAwait(false);
            return;
        }

        if ((KernelTools.Runs(request.Entry.Name) || request.Review || request.Skill is not null) && request.ToolHostTool is null)
        {
            // A Kernel tool changes journal state only: no tool host is asked, no process is launched (plan revision 36).
            await new KernelToolRun(_scope).SettleAsync(operation, request, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.BeforeSend is { } before && !await BeforeSendAsync(operation, request, before, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        string tool = request.ToolHostTool ?? request.Entry.Name;
        ReadOnlyMemory<byte> sent = request.HostArguments ?? request.ArgsCanonical;
        var call = new ToolHostCall(
            Record.SessionId, Record.WorkspaceId, request.Tier, operation.Id, ticketId, tool, sent, request.HostArguments is null && request.ToolHostTool is null ? argsDigest : ActionDigests.ComputeArgsDigest(tool, sent.Span), operation.ActionDigest, request.TimeoutMs)
        {
            CommandDigest = request.CommandDigest,
        };
        await SendAsync(operation, call, request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What must be done after the start and before the send; false when it failed and the operation is settled.</summary>
    private async Task<bool> BeforeSendAsync(OperationRecord operation, OperationRequest request, Func<CancellationToken, Task> before, CancellationToken cancellationToken)
    {
        try
        {
            await before(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Nothing was sent, so nothing happened.
            await _scope.Journal.AppendAsync(new OpCancelled(operation.Id, EffectCertainty.None)).ConfigureAwait(false);
            return false;
        }
        catch (Ag1Exception failed)
        {
            await new KernelToolRun(_scope).FailAsync(operation, request, failed).ConfigureAwait(false);
            return false;
        }
    }

    private async Task SendAsync(OperationRecord operation, ToolHostCall call, OperationRequest request, CancellationToken cancellationToken)
    {
        var spool = new OutputSpool(_scope.Ports.Blobs);
        await using (spool.ConfigureAwait(false))
        {
            try
            {
                ToolHostResult result = await ExecuteAsync(operation, call, request, spool, cancellationToken).ConfigureAwait(false);
                IReadOnlyDictionary<string, BlobReference> streams = await spool.CompleteAsync().ConfigureAwait(false);
                await SettleAsync(operation, request, result, streams, spool).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException stopped)
            {
                _scope.Options.OfflineTrace?.Invoke(stopped);
                // Stopped without a receipt. A tier that cannot write cannot have changed anything.
                EffectCertainty effect = request.Tier == ContainmentTier.ReadOnly ? EffectCertainty.None : EffectCertainty.Unknown;
                await _scope.Journal.AppendAsync(new OpCancelled(operation.Id, effect)).ConfigureAwait(false);
            }
            catch (ContainmentException notStarted)
            {
                // The tool host could not be started inside its tier, and the launcher fails closed (§7.8): the call never left and
                // nothing ran. Its words are the call's result (2026-12-03): for a sandbox Windows has no room for, they say that
                // running it again cannot help and what the user can do. A shell command is then offered with the user's full rights
                // where the level allows it (FullRights: asked in Standard, run in Full access); in Locked down the refusal stands.
                await new KernelToolRun(_scope).FailAsync(operation, request, notStarted).ConfigureAwait(false);
            }
            catch (Exception failed) when (!Turns.Unexpected.IsFatal(failed))
            {
                _scope.Options.OfflineTrace?.Invoke(failed);
                // The request left and no trustworthy answer came back, whatever the failure: the effect is not known (SI-12;
                // audit 2026-12-02 K1, K2).
                await _scope.Journal.AppendAsync(new OpInterrupted(operation.Id, EffectCertainty.Unknown)).ConfigureAwait(false);
            }
        }

        if (operation.Effect == EffectCertainty.Unknown && request.ProbeArguments is { } probe)
        {
            await new EffectResolver(_scope, this).ResolveAsync(operation, request.Entry, probe).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Sends the call. For a tool that can reach the network from tier T3, the Host's egress gate is open for the
    /// operation while the call runs, and closed again before anything of the outcome is recorded: the Host stops
    /// and records every request of the operation that is still open first (design spec §7.6, "Component").
    /// </summary>
    private async Task<ToolHostResult> ExecuteAsync(OperationRecord operation, ToolHostCall call, OperationRequest request, OutputSpool spool, CancellationToken cancellationToken)
    {
        if (_scope.Ports.Egress is not { } egress || !request.Entry.Egress || request.Tier != ContainmentTier.WriteNet)
        {
            return await _scope.Ports.ToolHost.ExecuteAsync(call, spool, cancellationToken).ConfigureAwait(false);
        }

        // The turn's egress list goes with the grant: an addition to it counts from the next turn (plan revision 10).
        // A removal counts at once (revision 19, S-P3-24): what was listed at admission and is listed still.
        IReadOnlyList<EgressAllowEntry> listed = _scope.Watch.Current is { } current ? [.. _scope.Policy.Egress.Where(current.Egress.Contains)] : _scope.Policy.Egress;
        var grant = new EgressGrant(Record.SessionId, operation.Id, request.Origins ?? [], Authorized: OriginsOpened(operation, request), Listed: listed);
        using var ledger = new EgressLedger(_scope.Journal, operation.Id);
        IAsyncDisposable gate = egress.Open(grant, ledger);
        await using (gate.ConfigureAwait(false))
        {
            return await _scope.Ports.ToolHost.ExecuteAsync(call, spool, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Step 5: the receipt is checked against what arrived, stored, and the outcome journaled.</summary>
    /// <remarks>
    /// A stream the blob store refused (<see cref="OutputSpool.Lost"/>) is checked against the receipt as a stored one is, by the size and digest
    /// of what arrived; the outcome is journaled with it, and nothing records it as an artifact (2026-12-11).
    /// </remarks>
    private async Task SettleAsync(OperationRecord operation, OperationRequest request, ToolHostResult result, IReadOnlyDictionary<string, BlobReference> streams, OutputSpool spool)
    {
        ToolReceipt receipt = ToolReceiptCodec.Decode(result.Receipt.Span);
        bool accounted = receipt.Streams.Count == streams.Count + spool.Lost.Count
            && receipt.Streams.All(stream => string.Equals(stream.Name, ToolStreams.Output, StringComparison.Ordinal)
                ? spool.Command.Received is { } raw && raw.Digest == stream.Sha256 && raw.Size == stream.Bytes
                : (streams.TryGetValue(stream.Name, out BlobReference sent) || spool.Lost.TryGetValue(stream.Name, out sent)) && sent.Digest == stream.Sha256 && sent.Size == stream.Bytes);
        if (!accounted || !string.Equals(receipt.Tool, request.ToolHostTool ?? request.Entry.Name, StringComparison.Ordinal) || ToolReceiptCodec.Digest(result.Receipt.Span) != result.ResultDigest)
        {
            throw new ToolException(ErrorCodes.ToolReceiptInvalid, "The tool host's receipt does not account for what it sent.");
        }

        ToolReceipt wire = receipt;
        receipt = spool.Command.ForStorage(wire);
        BlobReference stored = await ReceiptStore.StoreAsync(_scope.Ports.Blobs, ReferenceEquals(receipt, wire) ? result.Receipt : ToolReceiptCodec.Encode(receipt)).ConfigureAwait(false);

        // A stopped command is not taken at its word for what it finished: where it could have changed
        // something, the effect of a cancelled operation is recorded as unknown.
        EffectCertainty whenStopped = receipt.Effect == EffectCertainty.None ? EffectCertainty.None : EffectCertainty.Unknown;
        EventPayload outcome = result.Status switch
        {
            ToolStatus.Succeeded when receipt.Error is null => new OpSucceeded(operation.Id, stored.Digest, receipt.Effect),
            ToolStatus.Cancelled => new OpCancelled(operation.Id, whenStopped),
            _ => new OpFailed(operation.Id, stored.Digest, receipt.Effect, receipt.Error?.Code ?? ErrorCodes.ToolHostFailed.Value),
        };
        var events = new List<EventPayload> { outcome };
        if (outcome is not OpCancelled && _scope.Journal.Guard.Failure(operation.Id, receipt) is { } retry)
        {
            events.Add(retry);
        }

        if (request.Settles is { } settles && outcome is not OpCancelled)
        {
            // After the outcome, in its batch (plan revision 41, R5).
            events.AddRange(await settles(operation, receipt, streams).ConfigureAwait(false));
        }

        if (outcome is not OpCancelled && KeptOutput.Record(request, operation.Id, streams, _scope.Ports.Ids) is { } kept)
        {
            // A command's output too long for its result is kept whole, in the outcome's batch, to be read back in parts (2026-12-11).
            events.Add(kept);
        }

        if (request.MutatesWorkspace && receipt.Effect == EffectCertainty.Committed)
        {
            events.Add(new SessionWorkspaceMutated(operation.Id));
        }

        // A command can read whatever its tier can, and in every tier that reaches beyond the workspace: system files,
        // installed programs, and folders every user may write (revision 31, measured). What it printed may therefore
        // come from outside, and the Host cannot tell what it read (SI-07).
        if (!Record.Tainted && request.Effect == ToolEffect.Execute)
        {
            events.Add(new SessionTainted(OutsideWorkspaceSource, operation.Id));
        }

        await _scope.Journal.AppendAsync([.. events]).ConfigureAwait(false);
    }
}
