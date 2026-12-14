using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Host.Control;
using Ag1.Host.Pipes;

namespace Ag1.Host.Sessions;

/// <summary>
/// The approver of one session: the owner connections that attend it (design spec §7.5, §7.10). An action is shown to each of
/// them, and the first answer counts. With no owner attending there is nobody to ask. Every question that is open is kept by its
/// approval id, so two asked at once (a subagent's and its parent's) never take each other's place (audit 2026-12-02, P7). An owner
/// that attends while questions are open is shown them all: a window that restarts gets its question back. When the last owner
/// leaves, the open questions wait <see cref="DetachGrace"/> for one to attend again, and are then denied: closing denies. A turn
/// outlives the window that sent it (P7): a question its session asks after every owner left is shown to the owners watching the
/// Host's events, and with none it waits the same grace period for one before it is denied. A session no owner ever attended asks
/// nobody, as before: its question is denied at once. A plan put to the owner (2026-12-10) is the exception to the grace period: nothing
/// runs while it waits, so it waits for an owner until it expires, and <c>ag1s plan show|accept|reject</c> can answer it from a terminal
/// that attends later; it is never answered by anyone but an owner.
/// </summary>
internal sealed class RemoteApprovalPresenter : IApprovalPresenter
{
    /// <summary>How long open questions wait for an owner after the last one left, before they are denied (P7).</summary>
    public static readonly TimeSpan DetachGrace = TimeSpan.FromSeconds(30);

    private readonly Func<CancellationToken, Task<bool>> _helloRequired;
    private readonly TimeProvider _time;
    private readonly Func<IReadOnlyList<ClientConnection>> _watchers;
    private readonly Lock _gate = new();
    private readonly List<ClientConnection> _owners = [];
    private readonly Dictionary<ApprovalId, Question> _open = [];
    private SessionId _session;
    private ITimer? _grace;
    private bool _attended;

    /// <summary>
    /// Creates the presenter; <paramref name="helloRequired"/> reads whether the policy requires Windows Hello (C36), and
    /// <paramref name="watchers"/>, when given, the owner connections that watch the Host's events now (P7).
    /// </summary>
    public RemoteApprovalPresenter(Func<CancellationToken, Task<bool>> helloRequired, TimeProvider time, Func<IReadOnlyList<ClientConnection>>? watchers = null)
    {
        _helloRequired = helloRequired;
        _time = time;
        _watchers = watchers ?? (static () => []);
    }

    /// <inheritdoc />
    public bool IsAttached
    {
        get
        {
            lock (_gate)
            {
                return _owners.Count > 0;
            }
        }
    }

    /// <summary>The first owner connection attending the session, which a host-control question of it is asked of; null with none.</summary>
    public ClientConnection? FirstOwner
    {
        get
        {
            lock (_gate)
            {
                return _owners.Count > 0 ? _owners[0] : null;
            }
        }
    }

    /// <summary>Whether a question of the session is open (plan revision 83, C28).</summary>
    public bool IsAsking
    {
        get
        {
            lock (_gate)
            {
                return _open.Count > 0;
            }
        }
    }

    /// <summary>
    /// What the session waits for the owner's answer to, for <c>session.list</c> (2026-12-11): a submitted plan before any other question,
    /// then the earliest approval, with the plan's title or the tool asked about; null when no question is open.
    /// </summary>
    public (string Kind, string For)? Waiting
    {
        get
        {
            lock (_gate)
            {
                ApprovalView[] views = [.. _open.Values.Select(static question => question.View)];
                return views.FirstOrDefault(static view => view.Reasons.Contains(Domain.Policy.AskReason.PlanAcceptance)) is { } plan
                    ? (SessionWaiting.Plan, plan.Fields.FirstOrDefault(static shown => string.Equals(shown.Label, "Plan", StringComparison.Ordinal))?.Value ?? plan.Tool)
                    : views.MinBy(static view => view.ExpiresUtc) is { } asked ? (SessionWaiting.Approval, asked.Tool) : null;
            }
        }
    }

    /// <summary>Whether questions are open and no owner attends: the last one left, and the grace period runs (P7).</summary>
    public bool IsOrphaned
    {
        get
        {
            lock (_gate)
            {
                return _open.Count > 0 && _owners.Count == 0;
            }
        }
    }

    /// <summary>Names the session whose questions this presenter shows.</summary>
    public void Bind(SessionId session) => _session = session;

    /// <summary>
    /// Lets a connection attend the session. Only an owner connection can be asked anything; one that was not attending is shown
    /// every question that is open, and ends the grace period of an orphaned one.
    /// </summary>
    public void Attach(ClientConnection connection)
    {
        if (!connection.IsOwner)
        {
            return;
        }

        Envelope[] open;
        lock (_gate)
        {
            if (_owners.Contains(connection))
            {
                return;
            }

            _owners.Add(connection);
            _attended = true;
            _grace?.Dispose();
            _grace = null;
            open = [.. _open.Values.Select(static question => question.Request)];
        }

        foreach (Envelope request in open)
        {
            // TrySendAsync never throws: a connection that is gone is simply not shown it.
            _ = connection.TrySendAsync(request);
        }
    }

    /// <summary>Removes a connection that has closed; the last one to leave starts the grace period of the open questions.</summary>
    public void Detach(ClientConnection connection)
    {
        lock (_gate)
        {
            if (_owners.Remove(connection) && _owners.Count == 0 && _open.Count > 0)
            {
                _grace?.Dispose();
                _grace = null;
                StartGrace();
            }
        }
    }

    /// <summary>Starts the grace period of the open questions unless it runs; called under the gate with no owner attending.</summary>
    private void StartGrace() =>
        _grace ??= _time.CreateTimer(static state => ((RemoteApprovalPresenter)state!).DenyOrphaned(), this, DetachGrace, Timeout.InfiniteTimeSpan);

    /// <summary>
    /// Takes an answer from a connection. It counts only when that connection attends the session as an owner
    /// and the answer names an approval that is open. A plan is never answered by a client with nobody at it (2026-12-11): its
    /// unattended denial is not taken, and the plan waits for the owner.
    /// </summary>
    /// <returns>Whether the answer was for an open approval and carried the digest of the action that was shown.</returns>
    public bool TryAnswer(ClientConnection from, ApprovalAnswerBody body)
    {
        Question question;
        lock (_gate)
        {
            if (!_open.TryGetValue(body.ApprovalId, out Question? open) || !_owners.Contains(from)
                || (body.Unattended == true && open.View.Reasons.Contains(Domain.Policy.AskReason.PlanAcceptance)))
            {
                return false;
            }

            HelloGate.Require(open.Hello, body);
            question = open;
        }

        // An answer with another digest, or an approval whose account of what it showed the question does not accept (every field in
        // full, or under the owner's "Approval cards: Small" a truthful part of them, 2026-12-13), is passed on as it is: the kernel refuses
        // it and journals why (§7.10 rules 1 and 6; revision 19, S-P3-42).
        ApprovalView shown = question.View;
        bool good = body.ActionDigest == shown.ActionDigest && (body.Decision != ApprovalDecision.Approve || ApprovalField.Accepted(shown.Fields, body.Displayed, shown.Small));
        // What the owner says of a plan they deny goes to the model (2026-12-10); any other answer carries nothing more.
        string? said = body.Decision == ApprovalDecision.Deny && shown.Reasons.Contains(Domain.Policy.AskReason.PlanAcceptance) && body.Reason?.Trim() is { Length: > 0 } text
            ? text[..Math.Min(text.Length, ApprovalLimits.MaxReason)]
            : null;
        bool unattended = body.Unattended == true && body.Decision != ApprovalDecision.Approve;
        return question.Answer.TrySetResult(new ApprovalAnswer(body.ApprovalId, body.ActionDigest, body.Decision, body.Displayed, body.ForSession == true, said, unattended)) && good;
    }

    /// <inheritdoc />
    public void Withdrawing(ApprovalId approvalId, string reason)
    {
        lock (_gate)
        {
            if (_open.TryGetValue(approvalId, out Question? question))
            {
                question.Withdrawn = reason;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask<ApprovalAnswer> PresentAsync(ApprovalView view, CancellationToken cancellationToken)
    {
        bool hello = HelloGate.Guards(view) && await _helloRequired(cancellationToken).ConfigureAwait(false);
        var request = new Envelope(EnvelopeKind.Event, 0, UiMethods.ApprovalRequested, IpcBody.Encode(HelloGate.Mark(UiMessages.ToBody(_session, view), hello)));
        var question = new Question(view, hello, request);
        ClientConnection[] owners;
        bool attended;
        lock (_gate)
        {
            _open[view.ApprovalId] = question;
            owners = [.. _owners];
            attended = _attended;
        }

        try
        {
            bool shown = false;
            foreach (ClientConnection owner in owners)
            {
                shown |= await owner.TrySendAsync(request).ConfigureAwait(false);
            }

            if (!shown && !attended)
            {
                // Nobody could be shown the action, so nobody can have agreed to it.
                return new ApprovalAnswer(view.ApprovalId, view.ActionDigest, ApprovalDecision.Deny);
            }

            if (!shown)
            {
                // The turn outlived its window (P7): an owner watching the Host is shown it now, or one has the grace period to come.
                Wait();
            }

            await using CancellationTokenRegistration withdrawn = cancellationToken.Register(() => question.Answer.TrySetCanceled(cancellationToken));
            return await question.Answer.Task.ConfigureAwait(false);
        }
        finally
        {
            string reason;
            ClientConnection[] told;
            lock (_gate)
            {
                _open.Remove(view.ApprovalId);
                reason = question.Withdrawn ?? (question.Answer.Task.IsCompletedSuccessfully ? "answered" : "cancelled");

                // Whoever was shown it, at the start or on attending since.
                told = [.. owners.Union(_owners)];
                if (_open.Count == 0)
                {
                    _grace?.Dispose();
                    _grace = null;
                }
            }

            var closed = new Envelope(EnvelopeKind.Event, 0, UiMethods.ApprovalClosed, IpcBody.Encode(new ApprovalClosedBody(view.ApprovalId, reason)));
            foreach (ClientConnection owner in told)
            {
                await owner.TrySendAsync(closed).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// A question that no attending owner could be shown: every owner watching the Host's events attends, and is shown what is open;
    /// with none, the grace period runs, and an owner that subscribes within it is shown the question (P7).
    /// </summary>
    private void Wait()
    {
        foreach (ClientConnection watcher in _watchers())
        {
            Attach(watcher);
        }

        lock (_gate)
        {
            if (_owners.Count == 0 && _open.Count > 0)
            {
                StartGrace();
            }
        }
    }

    /// <summary>The grace period ended: unless an owner attends again, every open question is denied but a plan's, which waits until it expires.</summary>
    private void DenyOrphaned()
    {
        Question[] open;
        lock (_gate)
        {
            if (_owners.Count > 0)
            {
                return;
            }

            _grace?.Dispose();
            _grace = null;
            open = [.. _open.Values.Where(static question => !question.View.Reasons.Contains(Domain.Policy.AskReason.PlanAcceptance))];
        }

        foreach (Question question in open)
        {
            question.Answer.TrySetResult(new ApprovalAnswer(question.View.ApprovalId, question.View.ActionDigest, ApprovalDecision.Deny));
        }
    }

    /// <summary>One open question: what was shown, its answer to come, and why it is withdrawn when it is.</summary>
    private sealed class Question(ApprovalView view, bool hello, Envelope request)
    {
        public ApprovalView View { get; } = view;

        public bool Hello { get; } = hello;

        public Envelope Request { get; } = request;

        public TaskCompletionSource<ApprovalAnswer> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? Withdrawn { get; set; }
    }
}
