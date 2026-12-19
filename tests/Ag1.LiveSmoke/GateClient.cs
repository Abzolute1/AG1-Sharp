using System.IO.Pipes;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;

namespace Ag1.LiveSmoke;

/// <summary>
/// The gate's client of its Host, over the Host's real pipe and protocol. As the owner it answers what it is asked, narrowly: the
/// grant and revoke of its own temporary workspace, and an operation of the tools <c>edit</c> and <c>write</c>; an extended scenario
/// widens that for its own turns with <see cref="Allowed"/> (such as <c>web_fetch</c>, <c>check</c> or <c>toolchain.grant</c>);
/// everything else is denied. Each question and its answer is kept for the transcript.
/// </summary>
internal sealed class GateClient : IAsyncDisposable
{
    private static readonly string[] AllowedTools = ["edit", "write"];
    private static readonly string[] AllowedControls = [ApprovalSubjects.WorkspaceGrant, ApprovalSubjects.WorkspaceRevoke];

    private readonly Lock _gate = new();
    private readonly List<string> _asked = [];
    private readonly List<Task> _answers = [];
    private readonly Dictionary<string, int> _activity = new(StringComparer.Ordinal);
    private readonly TaskCompletionSource<(SessionId Session, TurnId Turn)> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The identity of the first active turn, without recording the model's streaming text.</summary>
    public Task<(SessionId Session, TurnId Turn)> FirstActivity => _first.Task;
    private NamedPipeClientStream? _pipe;
    private RpcClient? _rpc;
    private IReadOnlyList<string> _allowed = [];

    private GateClient()
    {
    }

    /// <summary>Each question the Host asked and how it was answered, in order.</summary>
    public IReadOnlyList<string> Asked
    {
        get
        {
            lock (_gate)
            {
                return [.. _asked];
            }
        }
    }

    /// <summary>Further tools and control subjects approved while it is set, besides the fixed ones; empty outside the scenario that set it.</summary>
    public IReadOnlyList<string> Allowed
    {
        get
        {
            lock (_gate)
            {
                return _allowed;
            }
        }

        set
        {
            lock (_gate)
            {
                _allowed = value;
            }
        }
    }

    /// <summary>Whether every question is approved: only the supervised local trial sets it, for its own scratch workspace.</summary>
    public bool ApproveAll { get; set; }

    /// <summary>Whether operation questions are left unanswered, as an owner who is away leaves them: only the local trial sets it.</summary>
    public bool Hold { get; set; }

    /// <summary>Whether every operation question is denied, <c>edit</c> and <c>write</c> included: only the local trial's <c>--approve none</c> sets it.</summary>
    public bool DenyOperations { get; set; }

    /// <summary>Connects to the Host serving <paramref name="pipeName"/>, asking for the owner role.</summary>
    public static async Task<GateClient> ConnectAsync(string pipeName, IRandomSource random, CancellationToken cancellationToken)
    {
        var client = new GateClient();
        try
        {
            client._pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client._pipe.ConnectAsync(10_000, cancellationToken).ConfigureAwait(false);
            client._rpc = await RpcClient.ConnectAsync(client._pipe, IpcProtocol.OwnerRole, "ag1s-live-smoke", random, client.OnEventAsync, cancellationToken).ConfigureAwait(false);
            return client;
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Calls <paramref name="method"/>; cancelling asks the Host to cancel and still waits for its answer.</summary>
    public Task<TResponse> CallAsync<TRequest, TResponse>(string method, TRequest body, CancellationToken cancellationToken)
        where TRequest : class
        where TResponse : class =>
        _rpc!.CallAsync<TRequest, TResponse>(method, body, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        Task[] pending;
        lock (_gate)
        {
            pending = [.. _answers];
        }

        try
        {
            await Task.WhenAll(pending).ConfigureAwait(false);
        }
        catch (Exception ended) when (ended is HostCallException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            // An answer the Host no longer took changes nothing now.
        }

        if (_rpc is { } rpc)
        {
            await rpc.DisposeAsync().ConfigureAwait(false);
        }

        if (_pipe is { } pipe)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>How many <c>turn.activity</c> events of each state came (the second campaign of 2026-12-04): the running line's feed, counted.</summary>
    public IReadOnlyDictionary<string, int> Activity
    {
        get
        {
            lock (_gate)
            {
                return new Dictionary<string, int>(_activity, StringComparer.Ordinal);
            }
        }
    }

    private ValueTask OnEventAsync(Envelope envelope)
    {
        if (string.Equals(envelope.Method, UiMethods.TurnActivity, StringComparison.Ordinal))
        {
            TurnActivityBody activity = IpcBody.Decode<TurnActivityBody>(envelope.Body);
            _first.TrySetResult((activity.SessionId, activity.TurnId));
            lock (_gate)
            {
                _activity[activity.State] = _activity.GetValueOrDefault(activity.State) + 1;
            }

            return ValueTask.CompletedTask;
        }

        if (!string.Equals(envelope.Method, UiMethods.ApprovalRequested, StringComparison.Ordinal))
        {
            return ValueTask.CompletedTask;
        }

        ApprovalRequestedBody asked = IpcBody.Decode<ApprovalRequestedBody>(envelope.Body);
        if (Hold && string.Equals(asked.Subject, ApprovalSubjects.Operation, StringComparison.Ordinal))
        {
            lock (_gate)
            {
                _asked.Add($"{asked.Subject} {asked.Tool}: held");
            }

            return ValueTask.CompletedTask;
        }

        bool operation = string.Equals(asked.Subject, ApprovalSubjects.Operation, StringComparison.Ordinal);
        bool allowed = operation ? AllowedTools.Contains(asked.Tool, StringComparer.Ordinal) : AllowedControls.Contains(asked.Subject, StringComparer.Ordinal);
        allowed |= Allowed.Contains(operation ? asked.Tool : asked.Subject, StringComparer.Ordinal) || ApproveAll;
        allowed &= !(operation && DenyOperations);
        var answer = new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, allowed ? ApprovalDecision.Approve : ApprovalDecision.Deny, asked.DisplayDigests());

        // The answer's response comes on the loop that runs this handler, so it is not awaited here.
        Task sent = _rpc!.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, answer, CancellationToken.None);
        lock (_gate)
        {
            _asked.Add($"{asked.Subject} {asked.Tool}: {(allowed ? "approved" : "denied")}");
            _answers.Add(sent);
        }

        return ValueTask.CompletedTask;
    }
}
