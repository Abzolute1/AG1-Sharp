using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal;
using Xunit;

namespace Ag1.Testing.Journals;

/// <summary>
/// Drives a journal through a random but always legal sequence of sessions, operations, approvals, tickets,
/// workspace and policy changes, clean restarts and takeovers. The same seed always produces the same sequence.
/// It keeps its own small model of what is legal next, independent of the journal's projections.
/// </summary>
public sealed class RandomWorkload
{
    private const int MaxSessions = 4;

    private readonly TempJournal _journal;
    private readonly SeededRandomSource _random;
    private readonly List<SessionModel> _sessions = [];

    // The one policy, as the journal holds it (revision 19, S-P3-24): every session works under its revision.
    private PolicyDocument _policy = PolicyDocument.Default;
    private StreamVersion _policyVersion = StreamVersion.Empty;
    private JournalWriter _writer;

    private RandomWorkload(TempJournal journal, SeededRandomSource random, JournalWriter writer)
    {
        _journal = journal;
        _random = random;
        _writer = writer;
    }

    /// <summary>Runs <paramref name="steps"/> random steps against <paramref name="journal"/> and closes it cleanly.</summary>
    public static async Task RunAsync(TempJournal journal, ulong seed, int steps)
    {
        var workload = new RandomWorkload(journal, new SeededRandomSource(seed), await journal.OpenWriterAsync());
        for (int step = 0; step < steps; step++)
        {
            journal.Clock.Advance(TimeSpan.FromMilliseconds(workload._random.NextInt(100)));
            await workload.StepAsync();
        }

        await workload._writer.DisposeAsync();
    }

    private async Task StepAsync()
    {
        int roll = _random.NextInt(100);
        if (_sessions.Count == 0 || (roll < 5 && _sessions.Count < MaxSessions))
        {
            _sessions.Add(new SessionModel(await SessionScript.CreateAsync(_writer, _journal.Ids, _journal.Clock, _policy.Revision)));
        }
        else if (roll < 9)
        {
            await RestartAsync(takeover: _random.Chance(1, 2));
        }
        else
        {
            SessionModel session = _random.Pick(_sessions);
            await (session.State == SessionState.Active ? StepActiveAsync(session) : StepSuspendedAsync(session));
        }
    }

    private async Task StepActiveAsync(SessionModel session)
    {
        int roll = _random.NextInt(100);
        if (roll < 25)
        {
            session.Operations.Add(new OperationModel(await session.Script.ProposeAsync()));
        }
        else if (roll < 33)
        {
            await session.Script.AppendAsync(new SessionWorkspaceMutated());
        }
        else if (roll < 37)
        {
            await ChangePolicyAsync();
        }
        else if (roll < 40)
        {
            await session.Script.AppendAsync(new SessionSuspended(SuspendReason.Bug));
            session.State = SessionState.Suspended;
        }
        else if (roll < 41)
        {
            await CloseAsync(session);
        }
        else
        {
            await AdvanceSomeOperationAsync(session);
        }
    }

    /// <summary>Changes the one policy with a real policy event, and every active session takes the new revision in.</summary>
    private async Task ChangePolicyAsync()
    {
        SessionMode next = _policy.Mode == SessionMode.Interactive ? SessionMode.Autonomous : SessionMode.Interactive;
        PolicyDocument after = _policy.WithMode(next);
        AppendReceipt receipt = await _writer.AppendAsync(
            new AppendBatch(StreamId.Policy, _policyVersion, [EventRegistry.CreateEvent(EventId.New(_journal.Ids), new PolicyModeChanged(next, after.Revision))]),
            TestContext.Current.CancellationToken);
        (_policy, _policyVersion) = (after, receipt.NewVersion);
        foreach (SessionModel active in _sessions.Where(static active => active.State == SessionState.Active))
        {
            await active.Script.AppendAsync(new SessionPolicyChanged(after.Revision));
        }
    }

    private async Task StepSuspendedAsync(SessionModel session)
    {
        int roll = _random.NextInt(100);
        if (roll < 60)
        {
            await session.Script.AppendAsync(new SessionResumed());
            session.State = SessionState.Active;
            if (session.Script.Policy != _policy.Revision)
            {
                await session.Script.AppendAsync(new SessionPolicyChanged(_policy.Revision));
            }
        }
        else if (roll < 65)
        {
            await CloseAsync(session);
        }
        else
        {
            await AdvanceSomeOperationAsync(session);
        }
    }

    /// <summary>Closes a session and forgets it, so later steps keep working on sessions that can still do something.</summary>
    private async Task CloseAsync(SessionModel session)
    {
        await session.Script.AppendAsync(new SessionClosed());
        _sessions.Remove(session);
    }

    private async Task AdvanceSomeOperationAsync(SessionModel session)
    {
        List<OperationModel> movable = [.. session.Operations.Where(static o => o.CanMove)];
        if (movable.Count == 0)
        {
            if (session.State == SessionState.Active)
            {
                session.Operations.Add(new OperationModel(await session.Script.ProposeAsync()));
            }

            return;
        }

        OperationModel operation = _random.Pick(movable);
        switch (operation.State)
        {
            case OperationState.Proposed:
                await AdvanceProposedAsync(session, operation);
                break;
            case OperationState.AwaitingApproval:
                await AdvanceAwaitingAsync(session, operation);
                break;
            case OperationState.Authorized:
                await AdvanceAuthorizedAsync(session, operation);
                break;
            case OperationState.Started:
                await AdvanceStartedAsync(session, operation);
                break;
            default:
                await session.Script.AppendAsync(new OpEffectResolved(operation.Id, _random.Chance(1, 2) ? EffectCertainty.None : EffectCertainty.Committed));
                operation.Effect = EffectCertainty.None;
                break;
        }
    }

    private async Task AdvanceProposedAsync(SessionModel session, OperationModel operation)
    {
        switch (_random.NextInt(6))
        {
            case 0:
            case 1:
                operation.Ticket = await session.Script.AuthorizeByPolicyAsync(operation.Id);
                operation.State = OperationState.Authorized;
                break;
            case 2:
            case 3:
                operation.Approval = await session.Script.AskAsync(operation.Id);
                operation.ApprovalWorkspaceSeq = session.Script.WorkspaceMutationSeq;
                operation.ApprovalPolicy = session.Script.Policy;
                operation.State = OperationState.AwaitingApproval;
                break;
            case 4:
                await session.Script.AppendAsync(new OpDenied(operation.Id, "policy.deny"));
                operation.State = OperationState.Denied;
                break;
            default:
                await session.Script.AppendAsync(new OpCancelled(operation.Id, EffectCertainty.None));
                operation.State = OperationState.Cancelled;
                break;
        }
    }

    private async Task AdvanceAwaitingAsync(SessionModel session, OperationModel operation)
    {
        ApprovalId approval = operation.Approval!.Value;
        // Granted and consumed only under the policy's own revision (revision 19, S-P3-24).
        bool samePolicy = operation.ApprovalPolicy == _policy.Revision;
        bool current = operation.ApprovalWorkspaceSeq == session.Script.WorkspaceMutationSeq && operation.ApprovalPolicy == session.Script.Policy && samePolicy;
        if (!operation.Granted && samePolicy && _random.Chance(2, 3))
        {
            await session.Script.AppendAsync(new ApprovalGranted(approval));
            operation.Granted = true;
        }
        else if (operation.Granted && current && _random.Chance(3, 4))
        {
            operation.Ticket = await session.Script.ConsumeApprovalAsync(approval, operation.Id);
            operation.State = OperationState.Authorized;
        }
        else if (!operation.Granted && _random.Chance(1, 2))
        {
            await session.Script.AppendAsync(new ApprovalDenied(approval), new OpDenied(operation.Id, "user.denied"));
            operation.State = OperationState.Denied;
        }
        else if (_random.Chance(1, 2))
        {
            await session.Script.AppendAsync(new ApprovalExpired(approval), new OpExpired(operation.Id));
            operation.State = OperationState.Expired;
        }
        else
        {
            await session.Script.AppendAsync(new ApprovalVoided(approval, VoidReason.WorkspaceMutated), new OpVoided(operation.Id, VoidReason.WorkspaceMutated));
            operation.State = OperationState.Voided;
        }
    }

    private async Task AdvanceAuthorizedAsync(SessionModel session, OperationModel operation)
    {
        TicketId ticket = operation.Ticket!.Value;
        if (_random.Chance(4, 5))
        {
            await session.Script.StartAsync(operation.Id, ticket);
            operation.State = OperationState.Started;
            operation.Effect = EffectCertainty.Unknown;
        }
        else
        {
            await session.Script.AppendAsync(new TicketVoided(ticket, VoidReason.OperationCancelled), new OpCancelled(operation.Id, EffectCertainty.None));
            operation.State = OperationState.Cancelled;
            operation.Effect = EffectCertainty.None;
        }
    }

    private async Task AdvanceStartedAsync(SessionModel session, OperationModel operation)
    {
        Sha256Digest receipt = Sha256Digest.Compute(BitConverter.GetBytes(_random.NextInt(1_000)));
        switch (_random.NextInt(5))
        {
            case 0:
            case 1:
                EventPayload succeeded = new OpSucceeded(operation.Id, receipt, EffectCertainty.Committed);
                await (session.State == SessionState.Active
                    ? session.Script.AppendAsync(succeeded, new SessionWorkspaceMutated(operation.Id))
                    : session.Script.AppendAsync(succeeded));
                operation.State = OperationState.Succeeded;
                operation.Effect = EffectCertainty.Committed;
                break;
            case 2:
                await session.Script.AppendAsync(new OpFailed(operation.Id, receipt, EffectCertainty.None, "AG1-JRN-003"));
                operation.State = OperationState.Failed;
                operation.Effect = EffectCertainty.None;
                break;
            case 3:
                await session.Script.AppendAsync(new OpCancelled(operation.Id, EffectCertainty.Unknown));
                operation.State = OperationState.Cancelled;
                break;
            default:
                await session.Script.AppendAsync(new OpInterrupted(operation.Id, EffectCertainty.Unknown));
                operation.State = OperationState.Interrupted;
                break;
        }
    }

    /// <summary>Restarts the writer, cleanly or by takeover, and applies to the model what recovery does to the journal.</summary>
    private async Task RestartAsync(bool takeover)
    {
        JournalWriter previous = _writer;
        if (takeover)
        {
            _writer = await _journal.OpenWriterBypassingLockAsync();
            await previous.DisposeAsync();
        }
        else
        {
            await previous.DisposeAsync();
            _writer = await _journal.OpenWriterAsync();
        }

        await using JournalReader reader = _journal.OpenReader();
        foreach (SessionModel session in _sessions)
        {
            session.Script = session.Script.ContinueWith(_writer);
            session.Script.Version = await reader.GetStreamVersionAsync(session.Script.Stream, TestContext.Current.CancellationToken);
            if (session.State == SessionState.Active)
            {
                // Recovery suspends only a session it found with work in flight (revision 145): the journal says which.
                session.State = (await reader.FindSessionAsync(session.Script.SessionId, TestContext.Current.CancellationToken))!.State;
            }

            foreach (OperationModel operation in session.Operations)
            {
                operation.State = operation.State switch
                {
                    OperationState.Proposed or OperationState.AwaitingApproval or OperationState.Authorized => OperationState.Voided,
                    OperationState.Started => OperationState.Interrupted,
                    _ => operation.State,
                };
            }
        }
    }

    private sealed class SessionModel(SessionScript script)
    {
        public SessionScript Script { get; set; } = script;

        public SessionState State { get; set; } = SessionState.Active;

        public List<OperationModel> Operations { get; } = [];
    }

    private sealed class OperationModel(OperationId id)
    {
        public OperationId Id { get; } = id;

        public OperationState State { get; set; } = OperationState.Proposed;

        public EffectCertainty Effect { get; set; } = EffectCertainty.None;

        public ApprovalId? Approval { get; set; }

        public bool Granted { get; set; }

        public long ApprovalWorkspaceSeq { get; set; }

        public PolicyRevision ApprovalPolicy { get; set; }

        public TicketId? Ticket { get; set; }

        /// <summary>Whether some event may still legally be appended for this operation.</summary>
        public bool CanMove =>
            !OperationMachine.IsTerminal(State)
            || (State is OperationState.Interrupted or OperationState.Cancelled && Effect == EffectCertainty.Unknown);
    }
}
