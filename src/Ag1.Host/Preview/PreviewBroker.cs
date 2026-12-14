using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using Ag1.Host.Pipes;

namespace Ag1.Host.Preview;

/// <summary>
/// The way from a session's <c>preview</c> tool to the desktop's pane and back (design spec P9.0, plan revision 167), the path an
/// approval travels: the action goes as the event <c>preview.requested</c> to the owner connection that attached as the pane, and its
/// answer comes back as <c>preview.answer</c>. A pane that closes, or does not answer in the action's time, ends the call with a plain
/// refusal: a turn never waits on a desktop that went away.
/// </summary>
internal sealed class PreviewBroker
{
    /// <summary>How long a page has to load and be read.</summary>
    public static readonly TimeSpan OpenTime = TimeSpan.FromSeconds(20);

    /// <summary>How long a script has to finish, with its reading back.</summary>
    public static readonly TimeSpan ScriptTime = TimeSpan.FromSeconds(15);

    /// <summary>How long any other read has.</summary>
    public static readonly TimeSpan ReadTime = TimeSpan.FromSeconds(10);

    /// <summary>The most characters of an answer the model is given; a longer one is cut and says so.</summary>
    public const int MaxText = 48_000;

    private const string Gone = "The AG1 Sharp desktop app closed while the preview was being read, so nothing more was read. Ask the user to open the app if you still need to see the page.";

    private readonly Lock _gate = new();
    private readonly List<ClientConnection> _panes = [];
    private readonly Dictionary<string, Pending> _pending = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private readonly TaskCompletionSource _attached = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public PreviewBroker(TimeProvider time) => _time = time;

    /// <summary>Completes when a pane first attaches: a test of the desktop makes the session that is to be offered the tool after it.</summary>
    public Task Attached => _attached.Task;

    /// <summary>
    /// Whether a desktop app shows previews now: a session loaded now is offered the tool. A pane whose client has closed its pipe
    /// does not count, though the Host has not yet read the end of it (2026-12-11: the status said attached just after the app closed).
    /// </summary>
    public bool HasPane => Pane() is not null;

    /// <summary>Lets an owner connection show previews; the latest to attach is asked first.</summary>
    public void Attach(ClientConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (!connection.IsOwner)
        {
            throw new Ag1Exception(ErrorCodes.RoleNotPermitted, "Only the owner's desktop app shows previews.");
        }

        lock (_gate)
        {
            _panes.Remove(connection);
            _panes.Add(connection);
        }

        _attached.TrySetResult();
    }

    /// <summary>A connection closed: it shows no more previews, and every action it was asked ends with a plain refusal.</summary>
    public void Detach(ClientConnection connection)
    {
        Pending[] lost;
        lock (_gate)
        {
            _panes.Remove(connection);
            lost = [.. _pending.Values.Where(pending => pending.Pane == connection)];
        }

        foreach (Pending pending in lost)
        {
            pending.Answer.TrySetException(new ToolException(ErrorCodes.PreviewUnavailable, Gone));
        }
    }

    /// <summary>Takes an answer from a connection; it counts only from the pane that was asked, for a request that waits.</summary>
    public bool TryAnswer(ClientConnection from, PreviewAnswerBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        Pending? pending;
        lock (_gate)
        {
            if (!_pending.TryGetValue(body.RequestId, out pending) || pending.Pane != from)
            {
                return false;
            }
        }

        return pending.Answer.TrySetResult(body);
    }

    /// <summary>
    /// Sends one action of <paramref name="session"/> to the pane and waits for its answer, at most the action's time.
    /// </summary>
    /// <exception cref="ToolException">No pane, a pane that closed or did not answer in time, or the pane's own refusal.</exception>
    public async Task<PreviewAnswer> RunAsync(SessionId session, PreviewRequestBody request, CancellationToken cancellationToken) =>
        (await AskAsync(session, request, cancellationToken).ConfigureAwait(false)).Answer;

    /// <summary>As <see cref="RunAsync"/>, with the picture the pane took, in base64, for <c>picture</c> (row D-P8-106); null without one.</summary>
    /// <exception cref="ToolException">No pane, a pane that closed or did not answer in time, or the pane's own refusal.</exception>
    public async Task<(PreviewAnswer Answer, string? Picture)> AskAsync(SessionId session, PreviewRequestBody request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        TimeSpan most = TimeSpan.FromMilliseconds(request.TimeoutMs);
        // The pane is chosen and the action registered under one lock (2026-12-11): a pane that closes in between would otherwise
        // be detached without failing an action it never saw, which then waited its whole time and said the page was busy.
        Pending pending;
        lock (_gate)
        {
            pending = new Pending(Pane() ?? throw new ToolException(ErrorCodes.PreviewUnavailable, NoPane));
            _pending[request.RequestId] = pending;
        }

        try
        {
            var envelope = new Envelope(EnvelopeKind.Event, 0, PreviewMethods.Requested, IpcBody.Encode(request with { SessionId = session }));
            if (!await pending.Pane.TrySendAsync(envelope).ConfigureAwait(false))
            {
                throw new ToolException(ErrorCodes.PreviewUnavailable, Gone);
            }

            PreviewAnswerBody answer;
            try
            {
                answer = await pending.Answer.Task.WaitAsync(most, _time, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException late)
            {
                throw new ToolException(ErrorCodes.PreviewFailed, string.Create(CultureInfo.InvariantCulture, $"The preview did not answer within {most.TotalSeconds:0} seconds. The page may be busy in a long loop; try reload, then read it again."), late);
            }

            if (answer.Refusal is { } refusal)
            {
                throw new ToolException(ErrorCodes.PreviewFailed, Cut(refusal, 1_000));
            }

            IReadOnlyList<PreviewBlocked> blocked = [.. (answer.Blocked ?? []).Take(PreviewAnswer.MaxBlocked).Select(static one => new PreviewBlocked(one.Method, one.Location, one.Reason, one.Address))];
            return (new PreviewAnswer(Cut(answer.Text ?? string.Empty, MaxText), answer.Origin, blocked), answer.Picture);
        }
        finally
        {
            lock (_gate)
            {
                _pending.Remove(request.RequestId);
            }
        }
    }

    /// <summary>What a call is told when no desktop app shows previews.</summary>
    public const string NoPane = "The preview needs the AG1 Sharp desktop app, and it is not open, so nothing was opened. Ask the user to open the app if you need to see the page.";

    /// <summary>The latest pane to attach whose client is still there; null when there is none.</summary>
    private ClientConnection? Pane()
    {
        lock (_gate)
        {
            return _panes.LastOrDefault(static pane => !pane.HasLeft);
        }
    }

    private static string Cut(string text, int most) =>
        text.Length <= most ? text : string.Concat(text.AsSpan(0, most), string.Create(CultureInfo.InvariantCulture, $"\n[cut: {text.Length - most} more characters were not shown]"));

    /// <summary>One action sent and its answer to come.</summary>
    private sealed class Pending(ClientConnection pane)
    {
        public ClientConnection Pane { get; } = pane;

        public TaskCompletionSource<PreviewAnswerBody> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
