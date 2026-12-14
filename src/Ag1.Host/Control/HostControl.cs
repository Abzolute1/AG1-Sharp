using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Host.Pipes;
using Ag1.Journal;
using Ag1.Kernel.Sessions;

namespace Ag1.Host.Control;

/// <summary>
/// The owner's question about a host-control action (design spec P3.5 batch 3, S-P3-28, SI-11): asked of the
/// connection that made the request, through <c>approval.requested</c> and <c>approval.answer</c>, digest-bound,
/// single-use and expiring (600 seconds, then 30), and journaled on the stream the action changes. Nobody to ask
/// is a denial; so is a connection that goes away, an answer that carries another digest, or an approval that does
/// not show every field displayed. A policy change voids a question asked under the policy before it.
/// </summary>
internal sealed class HostControl
{
    private const int MaxAttempts = 5;

    private readonly IJournalWriter _writer;
    private readonly JournalReader _reader;
    private readonly IIdSource _ids;
    private readonly TimeProvider _time;
    private readonly bool _autoApproveDevHeadless;
    private readonly Lock _gate = new();
    private readonly List<Question> _open = [];

    public HostControl(IJournalWriter writer, JournalReader reader, IIdSource ids, TimeProvider time, bool autoApproveDevHeadless = false)
    {
        _writer = writer;
        _reader = reader;
        _ids = ids;
        _time = time;
        _autoApproveDevHeadless = autoApproveDevHeadless;
    }

    /// <summary>
    /// Whether the owner's "Approval cards" is Small (their decision of 2026-12-13), read when each question is asked: such a question may
    /// be approved from the small card, its answer listing truthfully the fields it showed in full. Null, every field must be shown first.
    /// </summary>
    public Func<bool>? SmallApprovals { get; set; }

    /// <summary>
    /// Why a question was denied by a client with nobody at it (2026-12-12): no person decided, which a caller may need to tell apart from
    /// an owner's no.
    /// </summary>
    public const string NobodyAtTheClient = "Nobody at the client could answer, so the change was denied; nothing was changed.";

    /// <summary>
    /// Asks <paramref name="from"/> about <paramref name="action"/> and waits for the answer. Returns the granted
    /// approval, which the caller spends in the batch that applies the action.
    /// </summary>
    /// <exception cref="Ag1Exception">
    /// <c>AG1-IPC-004</c> when the connection is not an owner's, <c>AG1-POL-001</c> when it was denied or nobody could be asked, <c>AG1-AUT-012</c> when it expired,
    /// <c>AG1-AUT-015</c> when the policy changed while it was asked.
    /// </exception>
    /// <exception cref="OperationCanceledException">The request was cancelled or its connection closed; the approval was denied.</exception>
    public async Task<ControlConsumption> AskAsync(ClientConnection from, ControlAction action, CancellationToken cancellationToken)
    {
        // Only an owner can answer (§7.5): a question to any other connection could never be answered.
        if (!from.IsOwner)
        {
            throw new Ag1Exception(ErrorCodes.RoleNotPermitted, $"Only an owner can be asked about '{action.Subject}'; this connection is {from.Role}.");
        }

        // With Windows Hello required, every host-control question needs it (plan revision 92, C36).
        bool hello = (await PolicyStore.ReadAsync(_reader, cancellationToken).ConfigureAwait(false)).HelloRequired;
        if (_autoApproveDevHeadless && !hello)
        {
            return await AutoApproveAsync(action, cancellationToken).ConfigureAwait(false);
        }

        ApprovalId id = ApprovalId.New(_ids);
        var view = new ApprovalView(
            id,
            action.ActionDigest,
            action.Subject,
            Tier: null,
            ToolEffect.HostControl,
            action.Fields,
            [AskReason.HostControl],
            _time.GetUtcNow() + ApprovalMachine.RequestTimeToLive,
            Tainted: false)
        {
            Subject = action.Subject,
            Small = SmallApprovals?.Invoke() == true,
        };
        // The owner is shown the action's own subject; the journal records the one its schema admits (audit 2026-12-02, C4).
        await AppendAsync(action.Stream, [new ApprovalControlRequested(id, ApprovalSubjects.JournalSubjectOf(action.Subject), action.ActionDigest, action.PolicyRevision)], cancellationToken).ConfigureAwait(false);
        var question = new Question(from, view, action) { HelloRequired = hello };
        lock (_gate)
        {
            _open.Add(question);
        }

        try
        {
            return await DecideAsync(question, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _open.Remove(question);
            }

            await from.TrySendAsync(new Envelope(EnvelopeKind.Event, 0, UiMethods.ApprovalClosed, IpcBody.Encode(new ApprovalClosedBody(id, question.ClosedReason)))).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Takes an answer. Null when no open host-control question has that approval; otherwise whether it was the
    /// asking connection's answer, for the digest shown, and (to approve) with every field displayed.
    /// </summary>
    public bool? TryAnswer(ClientConnection from, ApprovalAnswerBody body)
    {
        Question? question;
        lock (_gate)
        {
            question = _open.Find(open => open.View.ApprovalId == body.ApprovalId);
        }

        if (question is null)
        {
            return null;
        }

        if (!ReferenceEquals(question.From, from))
        {
            return false;
        }

        HelloGate.Require(question.HelloRequired, body);
        var answer = new ApprovalAnswer(body.ApprovalId, body.ActionDigest, body.Decision, body.Displayed, Unattended: body.Unattended == true && body.Decision != ApprovalDecision.Approve);
        return question.Answer.TrySetResult(answer) && IsGood(question.View, answer);
    }

    /// <summary>
    /// Voids every open question asked under another policy than <paramref name="current"/> (revision 19,
    /// S-P3-24): journaled as <c>approval.voided{PolicyChanged}</c>, and the question is withdrawn. Returns how many.
    /// </summary>
    public async Task<int> PolicyChangedAsync(PolicyRevision current)
    {
        Question[] stale;
        lock (_gate)
        {
            stale = [.. _open.Where(open => open.Action.PolicyRevision != current)];
        }

        int voided = 0;
        foreach (Question question in stale)
        {
            if (question.TryClaim())
            {
                await AppendAsync(question.Action.Stream, [new ApprovalVoided(question.View.ApprovalId, VoidReason.PolicyChanged)], CancellationToken.None).ConfigureAwait(false);
                question.ClosedReason = "policyChanged";
                question.Voided.TrySetResult();
                voided++;
            }
        }

        return voided;
    }

    /// <summary>Spends <paramref name="consumption"/> in its own batch: a revoke's, before the entries are removed.</summary>
    public Task ConsumeAloneAsync(StreamId stream, ControlConsumption consumption, CancellationToken cancellationToken) =>
        AppendAsync(stream, [new ApprovalControlConsumed(consumption.ApprovalId, consumption.ActionDigest)], cancellationToken);

    /// <summary>
    /// Ends an approval its action did not spend, because applying it failed before the journal took it: voided
    /// with <paramref name="reason"/>, so that it is not left granted.
    /// </summary>
    public async Task AbandonAsync(StreamId stream, ControlConsumption consumption, VoidReason reason)
    {
        if (await _reader.FindApprovalAsync(consumption.ApprovalId, CancellationToken.None).ConfigureAwait(false) is { State: ApprovalState.Requested or ApprovalState.Granted })
        {
            await AppendAsync(stream, [new ApprovalVoided(consumption.ApprovalId, reason)], CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Appends <paramref name="payloads"/> as one batch at the stream's current version, reading it again after a concurrent append.</summary>
    public async Task AppendAsync(StreamId stream, IReadOnlyList<EventPayload> payloads, CancellationToken cancellationToken)
    {
        NewEvent[] events = [.. payloads.Select(payload => EventRegistry.CreateEvent(EventId.New(_ids), payload))];
        for (int attempt = 1; ; attempt++)
        {
            StreamVersion version = await _reader.GetStreamVersionAsync(stream, cancellationToken).ConfigureAwait(false);
            try
            {
                await _writer.AppendAsync(new AppendBatch(stream, version, events), cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (JournalException conflict) when (conflict.Code == ErrorCodes.ConcurrencyConflict && attempt < MaxAttempts)
            {
                // Another appender of this stream committed between the read and the append: read the version again.
            }
        }
    }

    private static bool IsGood(ApprovalView view, ApprovalAnswer answer) =>
        answer.ActionDigest == view.ActionDigest && (answer.Decision != ApprovalDecision.Approve || ApprovalField.Accepted(view.Fields, answer.Displayed, view.Small));

    /// <summary>
    /// AG1-dev's supervised-runner path, on only as <see cref="HostOptions.DevAutoApprove"/> says: never for a Host that serves the
    /// user's own default data directory. It leaves the same requested and granted journal evidence
    /// as a person approving the action, but does not emit an approval dialog. Windows Hello is never bypassed.
    /// </summary>
    private async Task<ControlConsumption> AutoApproveAsync(ControlAction action, CancellationToken cancellationToken)
    {
        ApprovalId id = ApprovalId.New(_ids);
        await AppendAsync(
            action.Stream,
            [
                new ApprovalControlRequested(id, ApprovalSubjects.JournalSubjectOf(action.Subject), action.ActionDigest, action.PolicyRevision),
                new ApprovalGranted(id),
            ],
            cancellationToken).ConfigureAwait(false);
        return new ControlConsumption(id, action.ActionDigest);
    }

    private async Task<ControlConsumption> DecideAsync(Question question, CancellationToken cancellationToken)
    {
        ApprovalId id = question.View.ApprovalId;
        StreamId stream = question.Action.Stream;
        if (!await question.From.TrySendAsync(new Envelope(EnvelopeKind.Event, 0, UiMethods.ApprovalRequested, IpcBody.Encode(HelloGate.Mark(question.Action.Session is { } session ? UiMessages.ToBody(session, question.View) : UiMessages.ToBody(question.View), question.HelloRequired)))).ConfigureAwait(false))
        {
            await EndAsync(question, new ApprovalDenied(id), "cancelled").ConfigureAwait(false);
            throw new Ag1Exception(ErrorCodes.ActionDenied, "Nobody could be asked, so the change was denied; nothing was changed.");
        }

        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        TimeSpan left = question.View.ExpiresUtc - _time.GetUtcNow();
        Task expiry = Task.Delay(left > TimeSpan.Zero ? left : TimeSpan.Zero, _time, waiting.Token);
        await Task.WhenAny(question.Answer.Task, question.Voided.Task, expiry).ConfigureAwait(false);
        await waiting.CancelAsync().ConfigureAwait(false);
        if (question.Voided.Task.IsCompleted)
        {
            throw new Ag1Exception(ErrorCodes.ApprovalStale, "The policy changed while this was asked; nothing was changed.");
        }

        if (!question.Answer.Task.IsCompleted)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                // The request was cancelled or its connection closed: closing denies.
                await EndAsync(question, new ApprovalDenied(id), "cancelled").ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }

            await EndAsync(question, new ApprovalExpired(id), "expired").ConfigureAwait(false);
            throw new Ag1Exception(ErrorCodes.ApprovalExpired, "Nobody answered within 10 minutes, so the change was not made.");
        }

        ApprovalAnswer answer = await question.Answer.Task.ConfigureAwait(false);
        if (answer.Decision != ApprovalDecision.Approve || !IsGood(question.View, answer))
        {
            await EndAsync(question, new ApprovalDenied(id), "answered").ConfigureAwait(false);
            throw new Ag1Exception(
                ErrorCodes.ActionDenied,
                answer.Unattended ? NobodyAtTheClient
                : answer.Decision != ApprovalDecision.Approve
                    ? "The change was denied; nothing was changed."
                    : "The approval did not carry the digest shown, or did not show every field in full, so the change was denied; nothing was changed.");
        }

        if (_time.GetUtcNow() >= question.View.ExpiresUtc)
        {
            await EndAsync(question, new ApprovalExpired(id), "expired").ConfigureAwait(false);
            throw new Ag1Exception(ErrorCodes.ApprovalExpired, "The approval came after the question expired, so the change was not made.");
        }

        if (!question.TryClaim())
        {
            throw new Ag1Exception(ErrorCodes.ApprovalStale, "The policy changed while this was asked; nothing was changed.");
        }

        question.ClosedReason = "answered";
        await AppendAsync(stream, [new ApprovalGranted(id, Small: ApprovalField.FromSmallCard(question.View.Fields, answer.Displayed) ? true : null)], CancellationToken.None).ConfigureAwait(false);
        return new ControlConsumption(id, question.View.ActionDigest);
    }

    /// <summary>Ends a question that was not granted; a question the policy change already voided is left as it is.</summary>
    private async Task EndAsync(Question question, EventPayload ended, string reason)
    {
        if (question.TryClaim())
        {
            question.ClosedReason = reason;
            await AppendAsync(question.Action.Stream, [ended], CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>One open question: who was asked, what they were shown, and who decides it first.</summary>
    private sealed class Question(ClientConnection from, ApprovalView view, ControlAction action)
    {
        private int _claimed;

        public ClientConnection From { get; } = from;

        public ApprovalView View { get; } = view;

        public ControlAction Action { get; } = action;

        public TaskCompletionSource<ApprovalAnswer> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Voided { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string ClosedReason { get; set; } = "cancelled";

        /// <summary>Whether an Approve needs Windows Hello, as the policy said when it was asked.</summary>
        public bool HelloRequired { get; init; }

        /// <summary>True for the one caller that decides how the question ends: its answer, its expiry, or a policy change.</summary>
        public bool TryClaim() => Interlocked.Exchange(ref _claimed, 1) == 0;
    }
}
