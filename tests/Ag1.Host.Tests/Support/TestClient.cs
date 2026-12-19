using System.IO.Pipes;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Testing;

namespace Ag1.Host.Tests.Support;

/// <summary>A UI client of the Host under test: every method by name, every event remembered, approvals answered by a rule the test sets.</summary>
internal sealed class TestClient : IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly List<Envelope> _events = [];
    private readonly List<Task<ApprovalAnswerResultBody>> _answers = [];
    private readonly List<Task<PreviewAnswerResultBody>> _previewAnswers = [];
    private readonly List<(Func<Envelope, bool> Matches, TaskCompletionSource Seen)> _waiting = [];
    private NamedPipeClientStream? _pipe;
    private RpcClient? _rpc;

    /// <summary>Decides the answer to an operation's approval; null leaves it unanswered.</summary>
    public Func<ApprovalRequestedBody, ApprovalAnswerBody?>? OnApproval { get; set; }

    /// <summary>
    /// Decides the answer to a host-control question (revision 19, S-P3-28); a null answer leaves it unanswered.
    /// By default it is approved in full, as by an owner at the console who agrees; a test about the question
    /// itself sets its own rule.
    /// </summary>
    public Func<ApprovalRequestedBody, ApprovalAnswerBody?> OnControlQuestion { get; set; } =
        static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Approve, asked.DisplayDigests());

    /// <summary>The host-control questions this client was asked, in order.</summary>
    public IReadOnlyList<ApprovalRequestedBody> ControlQuestions =>
        [.. EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Where(static asked => !string.Equals(asked.Subject, ApprovalSubjects.Operation, StringComparison.Ordinal))];

    /// <summary>Answers the preview's actions as a desktop pane would (plan revision 167); null leaves an action unanswered.</summary>
    public Func<PreviewRequestBody, PreviewAnswerBody?>? OnPreview { get; set; }

    /// <summary>What the Host said to each preview answer this client gave, in order.</summary>
    public Task<PreviewAnswerResultBody[]> PreviewAnswers
    {
        get
        {
            lock (_gate)
            {
                return Task.WhenAll(_previewAnswers);
            }
        }
    }

    /// <summary>While set and not completed, the client reads nothing more: every event waits here.</summary>
    public TaskCompletionSource? Stall { get; set; }

    /// <summary>Every event received so far, in order.</summary>
    public IReadOnlyList<Envelope> Events
    {
        get
        {
            lock (_gate)
            {
                return [.. _events];
            }
        }
    }

    /// <summary>What the Host said to each answer this client gave, in order.</summary>
    public Task<ApprovalAnswerResultBody[]> Answers
    {
        get
        {
            lock (_gate)
            {
                return Task.WhenAll(_answers);
            }
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<TestClient> ConnectAsync(string pipeName, string role)
    {
        var client = new TestClient();
        client._pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client._pipe.ConnectAsync(10_000, Ct);
        client._rpc = await RpcClient.ConnectAsync(client._pipe, role, "test-client", new SeededRandomSource(20261116), client.OnEventAsync, Ct);
        return client;
    }

    /// <summary>Answers every approval with yes, carrying the digest that was shown.</summary>
    public TestClient ApproveEverything()
    {
        OnApproval = static shown => new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Approve, shown.DisplayDigests());
        return this;
    }

    private ApprovalAnswerBody? Decide(ApprovalRequestedBody asked) =>
        string.Equals(asked.Subject, ApprovalSubjects.Operation, StringComparison.Ordinal) ? OnApproval?.Invoke(asked) : OnControlQuestion(asked);

    public Task<TResponse> CallAsync<TRequest, TResponse>(string method, TRequest body)
        where TRequest : class
        where TResponse : class =>
        _rpc!.CallAsync<TRequest, TResponse>(method, body, Ct);

    public Task<HostStatusBody> StatusAsync() => CallAsync<EmptyBody, HostStatusBody>(UiMethods.HostStatus, new EmptyBody());

    public Task<WorkspaceInfoBody> GrantAsync(string directory) => CallAsync<WorkspaceGrantBody, WorkspaceInfoBody>(UiMethods.WorkspaceGrant, new WorkspaceGrantBody(directory));

    public Task<SessionInfoBody> CreateSessionAsync(WorkspaceId workspace, string? transcript) =>
        CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspace, transcript));

    public Task<TurnResultBody> PromptAsync(SessionId session, string prompt) =>
        CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session, prompt));

    /// <summary>Sends a prompt whose request the test can cancel, which cancels the turn.</summary>
    public Task<TurnResultBody> PromptUntilAsync(SessionId session, string prompt, CancellationToken cancel) =>
        _rpc!.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session, prompt), cancel);

    public Task<PolicyBody> SetModeAsync(string mode) => CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody(mode));

    /// <summary>Shows the Host's previews, as the desktop's pane does.</summary>
    public Task<EmptyBody> AttachPreviewAsync() => CallAsync<EmptyBody, EmptyBody>(PreviewMethods.Attach, new EmptyBody());

    public Task<SubscribedBody> SubscribeAsync(long fromSeq = 0) => CallAsync<SubscribeBody, SubscribedBody>(UiMethods.EventsSubscribe, new SubscribeBody(fromSeq));

    /// <summary>Completes when an event that <paramref name="matches"/> has arrived; at once if one already has.</summary>
    public Task WaitForAsync(Func<Envelope, bool> matches)
    {
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_events.Exists(envelope => matches(envelope)))
            {
                return Task.CompletedTask;
            }

            _waiting.Add((matches, seen));
        }

        return seen.Task.WaitAsync(Ct);
    }

    /// <summary>Completes when an event of <paramref name="method"/> whose body <paramref name="matches"/> has arrived.</summary>
    public Task WaitForAsync<T>(string method, Func<T, bool> matches)
        where T : class =>
        WaitForAsync(envelope => string.Equals(envelope.Method, method, StringComparison.Ordinal) && matches(IpcBody.Decode<T>(envelope.Body)));

    /// <summary>
    /// Completes when an event that <paramref name="matches"/> has arrived while <paramref name="call"/>, the call that
    /// causes it, runs; fails at once when the call ends without it. The call cannot end before the event reaches this
    /// client: it is made on this connection, whose responses come on the loop that delivers events, after every event
    /// sent before them, or it waits on this client's answer. A call that ended first means the event will never come,
    /// so the test fails then, on no clock, instead of waiting for ever.
    /// </summary>
    public async Task WaitForAsync(Func<Envelope, bool> matches, Task call)
    {
        Task seen = WaitForAsync(matches);
        await Task.WhenAny(seen, call);
        if (!seen.IsCompleted)
        {
            string ended = call.Status == TaskStatus.RanToCompletion ? "returned" : $"ended {call.Status}: {call.Exception?.GetBaseException().Message}";
            throw new InvalidOperationException($"The call that was to cause the awaited event {ended} without it; the event cannot come now.");
        }

        await seen;
    }

    /// <summary>Completes when an event of <paramref name="method"/> that <paramref name="matches"/> has arrived while <paramref name="call"/> runs; fails when the call ends without it.</summary>
    public Task WaitForAsync<T>(string method, Func<T, bool> matches, Task call)
        where T : class =>
        WaitForAsync(envelope => string.Equals(envelope.Method, method, StringComparison.Ordinal) && matches(IpcBody.Decode<T>(envelope.Body)), call);

    /// <summary>
    /// A subscription has its own pump and pipe. A prompt on another connection can finish before
    /// the subscriber receives its frames. Bound the wait on the event itself and still require it.
    /// </summary>
    public Task WaitForBroadcastAsync<T>(string method, Func<T, bool> matches)
        where T : class => WaitForAsync(method, matches).WaitAsync(TimeSpan.FromSeconds(15), Ct);

    /// <summary>The events of one kind, decoded.</summary>
    public IReadOnlyList<T> EventsOf<T>(string method)
        where T : class =>
        [.. Events.Where(envelope => string.Equals(envelope.Method, method, StringComparison.Ordinal)).Select(static envelope => IpcBody.Decode<T>(envelope.Body))];

    public async ValueTask DisposeAsync()
    {
        Stall?.TrySetResult();
        if (_rpc is { } rpc)
        {
            await rpc.DisposeAsync();
        }

        if (_pipe is { } pipe)
        {
            await pipe.DisposeAsync();
        }
    }

    private async ValueTask OnEventAsync(Envelope envelope)
    {
        if (Stall is { } stall)
        {
            await stall.Task;
        }

        lock (_gate)
        {
            _events.Add(envelope);
            foreach ((Func<Envelope, bool> matches, TaskCompletionSource seen) in _waiting.ToArray())
            {
                if (matches(envelope))
                {
                    seen.TrySetResult();
                    _waiting.RemoveAll(waiter => ReferenceEquals(waiter.Seen, seen));
                }
            }
        }

        if (string.Equals(envelope.Method, UiMethods.ApprovalRequested, StringComparison.Ordinal)
            && Decide(IpcBody.Decode<ApprovalRequestedBody>(envelope.Body)) is { } answer)
        {
            // The answer's response arrives on the loop that is running this handler, so it is not awaited here.
            Task<ApprovalAnswerResultBody> sent = CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, answer);
            lock (_gate)
            {
                _answers.Add(sent);
            }
        }

        if (string.Equals(envelope.Method, PreviewMethods.Requested, StringComparison.Ordinal)
            && OnPreview?.Invoke(IpcBody.Decode<PreviewRequestBody>(envelope.Body)) is { } reply)
        {
            Task<PreviewAnswerResultBody> sent = CallAsync<PreviewAnswerBody, PreviewAnswerResultBody>(PreviewMethods.Answer, reply);
            lock (_gate)
            {
                _previewAnswers.Add(sent);
            }
        }
    }
}
