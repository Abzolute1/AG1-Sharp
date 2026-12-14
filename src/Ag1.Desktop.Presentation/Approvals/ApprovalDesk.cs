using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>
/// The requests for the owner's approval this connection was shown (plan revision 83, design notes C28), in
/// order of arrival, one in front at a time. It holds only what the Host sent and drops a request when it settles: once
/// answered, or when the Host closes it, or when the connection ends. It never shows a request as open that the Host did not
/// send on this connection.
/// </summary>
public sealed partial class ApprovalDesk : ObservableObject
{
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly List<ApprovalViewModel> _waiting = [];
    private HostConnection? _connection;

    private string? _ownGrant;
    private ApprovalViewModel? _reviewing;

    public ApprovalDesk(IUiDispatcher ui, TimeProvider time)
    {
        _ui = ui;
        _time = time;
    }

    /// <summary>The request in front; null when none waits.</summary>
    [ObservableProperty]
    public partial ApprovalViewModel? Current { get; private set; }

    /// <summary>What became of the last request that settled, in words; empty before any.</summary>
    [ObservableProperty]
    public partial string LastOutcome { get; private set; } = string.Empty;

    /// <summary>Where the request in front stands among those waiting, for example <c>1 of 2</c>; empty with one or none.</summary>
    public string Position => _waiting.Count < 2 ? string.Empty : string.Create(CultureInfo.CurrentCulture, $"1 of {_waiting.Count}");

    /// <summary>
    /// A goal's plan that waits for the owner's review (v11, stage D): it is not put in front by itself, but waits under the composer
    /// until the owner opens it with <see cref="Review"/> or sends it back; null when none waits.
    /// </summary>
    [ObservableProperty]
    public partial ApprovalViewModel? WaitingPlan { get; private set; }

    /// <summary>Puts the waiting plan in front, where it is read and answered as any request is.</summary>
    public void Review() => _ui.Post(() =>
    {
        _reviewing = WaitingPlan;
        Show();
    });

    /// <summary>Sends the waiting plan back: its request is denied, and the goal returns to planning (P4.4 contract 16).</summary>
    public async Task SendBackAsync(CancellationToken cancellationToken)
    {
        if (WaitingPlan is not { } plan || _connection is not { } connection)
        {
            return;
        }

        await plan.DenyAsync(connection, cancellationToken).ConfigureAwait(false);
        _ui.Post(() =>
        {
            Settled(plan);
            LastOutcome = plan.Outcome;
        });
    }

    /// <summary>Uses <paramref name="connection"/> for the answers; the requests of an earlier connection are gone.</summary>
    public void Use(HostConnection connection) => _ui.Post(() =>
    {
        _connection = connection;
        Drop(static request => request.Lost());
    });

    /// <summary>The connection ended: every request it was shown settles as lost.</summary>
    public void Lost() => _ui.Post(() =>
    {
        _connection = null;
        Drop(static request => request.Lost());
    });

    /// <summary>Takes in the Host's <c>approval.requested</c> and <c>approval.closed</c>; anything else is not its concern.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.Equals(envelope.Method, UiMethods.ApprovalRequested, StringComparison.Ordinal))
        {
            ApprovalRequestedBody request = IpcBody.Decode<ApprovalRequestedBody>(envelope.Body);
            _ui.Post(() =>
            {
                var shown = new ApprovalViewModel(request, _time);
                if (IsOwnGrant(request))
                {
                    _ownGrant = null;
                    _ = AnswerOwnAsync(shown);
                    return;
                }

                Add(shown);
            });
        }
        else if (string.Equals(envelope.Method, UiMethods.ApprovalClosed, StringComparison.Ordinal))
        {
            ApprovalClosedBody closed = IpcBody.Decode<ApprovalClosedBody>(envelope.Body);
            _ui.Post(() => Close(closed));
        }
    }

    /// <summary>
    /// Expects the one grant the desktop asks for by itself: its own folder, for New session (plan revision 136, on the owner's
    /// instruction of 2026-12-01 that starting a session must not ask). The next request to grant exactly
    /// <paramref name="directory"/> is approved without being shown, once; every other request is shown as always.
    /// </summary>
    public void ExpectOwnGrant(string directory) => _ui.Post(() => _ownGrant = directory);

    /// <summary>Windows Hello, for a request that needs it (C36); null where the desktop cannot ask it.</summary>
    public IHelloVerifier? Verifier { get; set; }

    /// <summary>Approves the request in front, when it may be approved.</summary>
    public Task ApproveAsync(CancellationToken cancellationToken) => AnswerAsync(approve: true, cancellationToken);

    /// <summary>Approves the request in front for the rest of its session too (the full-rights question).</summary>
    public Task ApproveForSessionAsync(CancellationToken cancellationToken) => AnswerAsync(approve: true, cancellationToken, forSession: true);

    /// <summary>Denies the request in front: the dialog's Deny, Escape and every way of closing it.</summary>
    public Task DenyAsync(CancellationToken cancellationToken) => AnswerAsync(approve: false, cancellationToken);

    private async Task AnswerAsync(bool approve, CancellationToken cancellationToken, bool forSession = false)
    {
        if (Current is not { } request || _connection is not { } connection)
        {
            return;
        }

        await (approve ? request.ApproveAsync(connection, Verifier, forSession, cancellationToken) : request.DenyAsync(connection, cancellationToken)).ConfigureAwait(false);
        if (!request.IsSettled)
        {
            // Nothing was sent (Approve before every field was read, or after expiry): the request stays open.
            return;
        }

        _ui.Post(() =>
        {
            Settled(request);
            LastOutcome = request.Outcome;
        });
    }

    private bool IsOwnGrant(ApprovalRequestedBody request) =>
        _ownGrant is { } own
        && string.Equals(request.Subject, Ag1.Domain.Authority.ApprovalSubjects.WorkspaceGrant, StringComparison.Ordinal)
        && request.Fields.Any(field => string.Equals(field.Label, "Directory", StringComparison.Ordinal) && string.Equals(field.Value, own, StringComparison.OrdinalIgnoreCase));

    /// <summary>Approves the desktop's own grant: every field counted as shown, the same answer the dialog would send.</summary>
    private async Task AnswerOwnAsync(ApprovalViewModel request)
    {
        if (_connection is not { } connection)
        {
            Add(request);
            return;
        }

        request.Viewed(0, 1, [.. request.Fields.Select(static _ => (0d, 1d))]);
        await request.ApproveAsync(connection, Verifier, CancellationToken.None).ConfigureAwait(false);
        if (!request.IsSettled)
        {
            _ui.Post(() => Add(request));
        }
    }

    private void Add(ApprovalViewModel request)
    {
        if (_waiting.Exists(waiting => string.Equals(waiting.ApprovalId, request.ApprovalId, StringComparison.Ordinal)))
        {
            return;
        }

        _waiting.Add(request);
        Show();
    }

    private void Close(ApprovalClosedBody closed)
    {
        string id = Ag1.Domain.Ids.TypedId.Format(closed.ApprovalId);
        if (_waiting.Find(waiting => string.Equals(waiting.ApprovalId, id, StringComparison.Ordinal)) is { } request)
        {
            request.Closed(closed.Reason);
            Settled(request);
        }
    }

    private void Settled(ApprovalViewModel request)
    {
        if (_waiting.Remove(request))
        {
            LastOutcome = request.Outcome;
            Show();
        }
    }

    private void Drop(Action<ApprovalViewModel> settle)
    {
        foreach (ApprovalViewModel request in _waiting)
        {
            settle(request);
            LastOutcome = request.Outcome;
        }

        _waiting.Clear();
        Show();
    }

    private void Show()
    {
        if (_reviewing is { } reviewing && !_waiting.Contains(reviewing))
        {
            _reviewing = null;
        }

        Current = _waiting.Find(request => !request.IsPlan || ReferenceEquals(request, _reviewing));
        WaitingPlan = _waiting.Find(request => request.IsPlan && !ReferenceEquals(request, _reviewing));
        OnPropertyChanged(nameof(Position));
    }
}
