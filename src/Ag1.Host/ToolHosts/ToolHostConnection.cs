using System.Collections.Concurrent;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Tools;
using Ag1.Host.Egress;

namespace Ag1.Host.ToolHosts;

/// <summary>
/// One tool host process inside a tier and the framed channel to it (design spec §7.5). The pipes of a
/// contained process cannot be read with a time limit, so every wait here races the read against a timer and,
/// when the timer wins, ends the whole job: that closes the pipes and ends the read. While it reads, a tool host's
/// own requests (plan revision 7: <c>egress.fetch</c>, and the event <c>egress.cancel</c>) are handed to the
/// egress service on tasks of their own and answered on this channel; their ids are a space apart from the Host's.
/// </summary>
internal sealed class ToolHostConnection : IAsyncDisposable
{
    /// <summary>How long a cancelled call may take to report what it did before the job is ended (§7.1 CO-4).</summary>
    public static readonly TimeSpan CancelGrace = TimeSpan.FromSeconds(2);

    /// <summary>How long after a call's own time limit the Host waits for the tool host to say so itself.</summary>
    public static readonly TimeSpan ResultGrace = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long the Host waits for a word from a tool host that reads the workspace for a revision or a manifest: its answer, or a
    /// <c>workspace.progress</c> event (2026-12-11). Before, it was the whole wait, and a 2 GiB workspace took 124 to 194 s on a busy
    /// machine, so a check, a goal's start or its completion failed with the tool host stopped; now only a tool host that says
    /// nothing this long is stopped.
    /// </summary>
    public static readonly TimeSpan RevisionSilence = TimeSpan.FromSeconds(120);

    /// <summary>
    /// The longest a revision or a manifest may take however it progresses: contract 9's 2 GiB read at about 1.2 MB/s, some 60 times
    /// slower than a quiet machine reads it. Past it the tool host is stopped as one that does not answer.
    /// </summary>
    public static readonly TimeSpan RevisionCeiling = TimeSpan.FromMinutes(30);

    private readonly IContainedProcess _process;
    private readonly FrameChannel _channel;
    private readonly TimeProvider _time;
    private readonly Task<string> _errors;
    private readonly EgressCaller _caller;
    private readonly IEgressHandler? _egress;
    // The process owns its jobs. A replacement process in the same tier owns none of them.
    private readonly ConcurrentDictionary<Domain.Ids.JobId, bool> _jobs = new();

    public bool OwnsJob(Domain.Ids.JobId job) => _jobs.ContainsKey(job);

    private readonly ConcurrentDictionary<Task, bool> _egressTasks = new();
    private ulong _nextId;
    private int _disposed;

    private ToolHostConnection(IContainedProcess process, TimeProvider time, LaunchRequest request, IEgressHandler? egress)
    {
        _process = process;
        _time = time;
        _caller = new EgressCaller(request.SessionId, request.Tier, this);
        _egress = egress;
        _channel = new FrameChannel(process.StandardOutput, process.StandardInput);

        // Nothing reads what the tool host writes to its error stream, but it must not fill up and block.
        _errors = DrainAsync(process.StandardError);
    }

    private static async Task<string> DrainAsync(Stream errors)
    {
        byte[] bytes = new byte[4096];
        int used = 0;
        while (used < bytes.Length)
        {
            int part = await errors.ReadAsync(bytes.AsMemory(used), CancellationToken.None).ConfigureAwait(false);
            if (part == 0)
            {
                break;
            }
            used += part;
        }
        if (used == bytes.Length)
        {
            await errors.CopyToAsync(Stream.Null, CancellationToken.None).ConfigureAwait(false);
        }
        string text = System.Text.Encoding.UTF8.GetString(bytes, 0, used);
        string[] labels =
        [
            "ci-entry", "ci-tools", "ci-config", "ci-sandbox", "ci-workspace", "ci-runner", "ci-serve", "ci-refused",
            "GetFileInformationByHandleEx", "GetFinalPathNameByHandle", "OpenDirectoryByPath", "FileIdInfo", "FileAttributeTagInfo",
            "was granted as workspace", "could not be opened", "not the directory", "ci-filelocked", "ci-released",
            "ci-directorylocked", "ci-selfdelete", "ci-swap", "ci-ownfile", "ci-executable",
            "ci-library", "ci-folder", "ci-manifest", "error 0.", "error 1.",
            "error 2.", "error 3.", "error 5.", "error 6.", "error 8.",
            "error 13.", "error 15.", "error 21.", "error 32.", "error 33.",
            "error 50.", "error 53.", "error 57.", "error 67.", "error 87.",
            "error 122.", "error 123.", "error 145.", "error 161.", "error 183.",
            "error 203.", "error 206.", "error 234.", "error 267.", "error 299.",
            "error 317.", "error 534.", "error 995.", "error 1008.", "error 1114.",
            "error 1168.", "error 1300.", "error 1314.", "error 1326.", "error 1355.",
            "error 1460.", "error 1920.", "error 4390.",
            "ci-malformed", "Unhandled exception", "Exception", "System.Type", "OutOfMemory", "ArgumentException", "InvalidOperationException", "workspace",
            "volume", "InvalidDataException", "NativeAOT", "module", "not a valid", "wrong", "access", "denied",
            "path", "FileNotFoundException", "not found", "identity", "Failed", "System.IO", "rules", "ToolHostConfig",
            "grant", "FileId", "require", "version", "globalization", "FrameProtocol", "server", "Method",
            "endpoint", "stale", "handle", "initialization", "COMException",
        ];
        return string.Join("/", labels.Where(word => text.Contains(word, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Told of each <c>workspace.progress</c> once it is taken, after which the next wait starts; for tests.</summary>
    internal Action<WorkspaceProgressBody>? Progressed { get; set; }

    /// <summary>Whether the process has ended, by itself or because its wall-clock limit passed.</summary>
    public bool HasExited => _process.Completion.IsCompleted;

    /// <summary>
    /// Starts a tool host and completes the handshake with it. Its egress requests go to <c>egress</c>; with none,
    /// the Host makes no request for it and every one is refused.
    /// </summary>
    /// <exception cref="ContainmentException">The process could not be started inside its tier.</exception>
    /// <exception cref="ToolException">The process started but did not complete the handshake.</exception>
    public static async Task<ToolHostConnection> StartAsync(
        IContainmentLauncher launcher, LaunchRequest request, IRandomSource random, TimeProvider time, string buildId, IEgressHandler? egress, CancellationToken cancellationToken)
    {
        IContainedProcess process = await launcher.LaunchAsync(request, cancellationToken).ConfigureAwait(false);
        var connection = new ToolHostConnection(process, time, request, egress);
        try
        {
            // The wait is for the tool host's hello, which comes once its process has started (C44); the rest of the handshake is
            // the Host's own two writes.
            await connection.WithinAsync(connection.HandshakeAsync(random, buildId), IpcProtocol.ToolHostStartTimeout, "complete the handshake").ConfigureAwait(false);
        }
        catch (ToolException failure)
        {
            _ = await Task.WhenAny(process.Completion, Task.Delay(TimeSpan.FromSeconds(2), time, CancellationToken.None)).ConfigureAwait(false);
            await connection.DisposeAsync().ConfigureAwait(false);
            string code = process.Completion.IsCompletedSuccessfully
                ? "ci-exit 0x" + (await process.Completion.ConfigureAwait(false)).ExitCode.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) : "ci-wait";
            string steps = connection._errors.IsCompletedSuccessfully ? await connection._errors.ConfigureAwait(false) : "ci-wait";
            throw new ToolException(failure.Code, code + " " + steps, failure);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return connection;
    }

    /// <summary>Runs one call to its result, passing output on as it arrives.</summary>
    /// <exception cref="OperationCanceledException">The call was cancelled and the tool host did not report a result in time; the job was ended.</exception>
    /// <exception cref="ToolException">No trustworthy result arrived. The connection must not be used again.</exception>
    public async Task<ToolHostResult> ExecuteAsync(ToolHostCall call, IToolOutputSink output, CancellationToken cancellationToken)
    {
        ulong id = ++_nextId;
        await SendAsync(new Envelope(EnvelopeKind.Request, id, ToolHostMethods.Execute, IpcBody.Encode(ToolHostMessages.ToBody(call)))).ConfigureAwait(false);
        Task<ToolHostResult> reading = ReadResultAsync(id, output);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var finished = new CancellationTokenSource();
        await using CancellationTokenRegistration registration = cancellationToken.Register(() => cancelled.TrySetResult());
        try
        {
            Task limit = Task.Delay(TimeSpan.FromMilliseconds(call.TimeoutMs) + ResultGrace, _time, finished.Token);
            Task first = await Task.WhenAny(reading, limit, cancelled.Task).ConfigureAwait(false);
            if (first == limit)
            {
                await StopAsync(reading).ConfigureAwait(false);
                throw new ToolException(ErrorCodes.ToolHostFailed, "The tool host did not answer within the call's time limit and was stopped.");
            }

            if (first == cancelled.Task)
            {
                // The tool host is asked to stop the call and say what it did. Without an answer the job is ended.
                await SendAsync(new Envelope(EnvelopeKind.Request, ++_nextId, ToolHostMethods.Cancel, IpcBody.Encode(new ToolCancelBody(call.OperationId)))).ConfigureAwait(false);
                Task grace = Task.Delay(CancelGrace, _time, finished.Token);
                if (await Task.WhenAny(reading, grace).ConfigureAwait(false) != reading)
                {
                    await StopAsync(reading).ConfigureAwait(false);
                    throw new OperationCanceledException(cancellationToken);
                }
            }

            ToolHostResult result = await reading.ConfigureAwait(false);
            if (call.Tool is "job" && call.CommandDigest is not null && result.Status == ToolStatus.Succeeded)
            {
                using var arguments = System.Text.Json.JsonDocument.Parse(call.ArgsCanonical);
                if (arguments.RootElement.GetProperty("action").GetString() is "start"
                    && Domain.Ids.JobId.TryParse(arguments.RootElement.GetProperty("jobId").GetString(), out Domain.Ids.JobId job))
                {
                    _jobs[job] = true;
                }
            }

            return result;
        }
        finally
        {
            await finished.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Tells the tool host to end <paramref name="job"/>'s process tree at once (plan revision 95, C39). An event, which nothing
    /// answers: it is written beside a call that may be running, whose reading it never disturbs.
    /// </summary>
    public Task StopJobAsync(Domain.Ids.JobId job) =>
        SendAsync(new Envelope(EnvelopeKind.Event, 0, ToolHostMethods.JobStop, IpcBody.Encode(new JobStopBody(job))));

    /// <summary>Asks the tool host for the revision of the workspace it serves.</summary>
    public async Task<WorkspaceRevision> GetWorkspaceRevisionAsync(WorkspaceRevisionMode mode)
    {
        ulong id = ++_nextId;
        await SendAsync(new Envelope(EnvelopeKind.Request, id, ToolHostMethods.WorkspaceRevision, IpcBody.Encode(new WorkspaceRevisionBody(mode)))).ConfigureAwait(false);
        Envelope response = await AnswerWhileReadingAsync(id, "report the workspace revision").ConfigureAwait(false);
        SourceAnswer.RequireAnswer(response, "the workspace revision");

        WorkspaceRevisionResultBody body = IpcBody.Decode<WorkspaceRevisionResultBody>(response.Body);
        return new WorkspaceRevision(body.Revision, body.FileCount, body.Bytes);
    }

    /// <summary>Asks the tool host for the files of its workspace that match <paramref name="globs"/> (plan revision 39, V5).</summary>
    public async Task<WorkspaceManifest> GetWorkspaceManifestAsync(IReadOnlyList<string> globs)
    {
        ulong id = ++_nextId;
        await SendAsync(new Envelope(EnvelopeKind.Request, id, ToolHostMethods.WorkspaceManifest, IpcBody.Encode(new WorkspaceManifestBody(globs)))).ConfigureAwait(false);
        Envelope response = await AnswerWhileReadingAsync(id, "report the manifest").ConfigureAwait(false);
        SourceAnswer.RequireAnswer(response, "the manifest");
        WorkspaceManifestResultBody body = IpcBody.Decode<WorkspaceManifestResultBody>(response.Body);
        return new WorkspaceManifest([.. body.Files.Select(static file => new ManifestEntry(file.Path, file.Sha256))], body.Bytes);
    }

    /// <summary>Ends the whole process tree and closes the channel.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // Close the transport before waiting for containment cleanup.  A tool host can lose its child while
        // its job/accounting cleanup is still unwinding; callers that are awaiting a result must see the broken
        // channel promptly instead of being held behind that cleanup forever.
        await _channel.DisposeAsync().ConfigureAwait(false);
        await _process.DisposeAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(_egressTasks.Keys).ConfigureAwait(false);
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException or Ag1Exception)
        {
            // An answer could not be written to a channel that has closed.
        }
        try
        {
            await _errors.ConfigureAwait(false);
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The error stream ended with the process.
        }
    }

    private async Task<bool> HandshakeAsync(IRandomSource random, string buildId)
    {
        Hello hello = Handshake.ReadHello(await ReceiveAsync().ConfigureAwait(false));
        if (!string.Equals(hello.Role, IpcProtocol.ToolHostRole, StringComparison.Ordinal) || Handshake.NegotiateVersion(hello.Versions) is not { } version)
        {
            throw new ToolException(ErrorCodes.ToolHostFailed, "What answered on the tool host's channel is not a tool host of this protocol.");
        }

        await SendAsync(Handshake.CreateHello(0, IpcProtocol.HostRole, buildId, random)).ConfigureAwait(false);
        await SendAsync(Handshake.CreateHelloAck(0, version, random)).ConfigureAwait(false);
        return true;
    }

    /// <summary>Reads the output events and the result of the call that was sent as request <paramref name="id"/>.</summary>
    private async Task<ToolHostResult> ReadResultAsync(ulong id, IToolOutputSink output)
    {
        while (true)
        {
            Envelope envelope = await ReceiveAsync(id).ConfigureAwait(false);
            switch (envelope)
            {
                case { Kind: EnvelopeKind.Event, Method: ToolHostMethods.Output }:
                    // The next frame is read only after the sink has taken this one: a slow store slows the tool.
                    await output.WriteAsync(ToolHostMessages.ReadChunk(IpcBody.Decode<ToolOutputBody>(envelope.Body)), CancellationToken.None).ConfigureAwait(false);
                    break;
                case { Kind: EnvelopeKind.Response, Method: ToolHostMethods.Result }:
                    return ToolHostMessages.ReadResult(IpcBody.Decode<ToolResultBody>(envelope.Body));
                case { Kind: EnvelopeKind.Error }:
                    throw new ToolException(ErrorCodes.ToolHostFailed, $"The tool host refused the call ({IpcBody.Decode<ErrorBody>(envelope.Body).Code}).");
                default:
                    throw new ToolException(ErrorCodes.ToolHostFailed, "The tool host sent something that is not part of a call.");
            }
        }
    }

    /// <summary>The next envelope that carries <paramref name="id"/>; answers to other requests, such as a cancel, are passed over.</summary>
    private async Task<Envelope> ReceiveAsync(ulong? id = null)
    {
        while (true)
        {
            Envelope? envelope;
            try
            {
                envelope = await _channel.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception broken) when (broken is IOException or ObjectDisposedException)
            {
                throw new ToolException(ErrorCodes.ToolHostFailed, "The channel to the tool host broke.", broken);
            }

            if (envelope is null)
            {
                throw new ToolException(ErrorCodes.ToolHostFailed, "The tool host ended before it answered.");
            }

            if (TakeEgress(envelope))
            {
                continue;
            }

            if (id is null || envelope.Id == id)
            {
                return envelope;
            }
        }
    }

    /// <summary>
    /// Hands a tool host's own request or cancel to the egress service and returns true; false for anything else.
    /// A request is answered on a task of its own, so that reading goes on while it is under way.
    /// </summary>
    private bool TakeEgress(Envelope envelope)
    {
        switch (envelope)
        {
            case { Kind: EnvelopeKind.Request, Method: EgressMethods.Fetch }:
                Track(_egress is { } egress
                    ? egress.FetchAsync(_caller, envelope.Id, envelope.Body, AnswerAsync)
                    : RefuseAsync(envelope.Id));
                return true;
            case { Kind: EnvelopeKind.Event, Method: EgressMethods.Cancel }:
                _egress?.Cancel(_caller, envelope.Body);
                return true;
            default:
                return false;
        }
    }

    /// <summary>With no egress service, a tool host in the network tier is told no operation may reach the network, and any other that the method is not available.</summary>
    private async Task RefuseAsync(ulong requestId)
    {
        (ErrorCode code, string message) = _caller.Tier == ContainmentTier.WriteNet
            ? (ErrorCodes.EgressNotInOperation, "No operation of this session that may reach the network is running.")
            : (ErrorCodes.MethodUnavailable, "Only a tool host in the network tier may ask the Host to make a request.");
        await AnswerAsync(new Envelope(EnvelopeKind.Error, requestId, EgressMethods.Fetch, IpcBody.Encode(new ErrorBody(code.Value, message)))).ConfigureAwait(false);
    }

    private ValueTask AnswerAsync(Envelope envelope) => _channel.WriteAsync(envelope, CancellationToken.None);

    private void Track(Task task)
    {
        _egressTasks.TryAdd(task, true);
        _ = task.ContinueWith(done => _egressTasks.TryRemove(done, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private async Task SendAsync(Envelope envelope)
    {
        try
        {
            await _channel.WriteAsync(envelope, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception broken) when (broken is IOException or ObjectDisposedException)
        {
            throw new ToolException(ErrorCodes.ToolHostFailed, "The channel to the tool host broke.", broken);
        }
    }

    /// <summary>
    /// The answer to request <paramref name="id"/>, a revision or a manifest, waited for while the tool host says how far it has read: each
    /// <c>workspace.progress</c> gives it another <see cref="RevisionSilence"/>, up to <see cref="RevisionCeiling"/> in all.
    /// </summary>
    private async Task<Envelope> AnswerWhileReadingAsync(ulong id, string what)
    {
        long started = _time.GetTimestamp();
        while (true)
        {
            TimeSpan left = RevisionCeiling - _time.GetElapsedTime(started);
            Envelope envelope = await WithinAsync(ReceiveAsync(id), left < RevisionSilence ? (left > TimeSpan.Zero ? left : TimeSpan.Zero) : RevisionSilence, what).ConfigureAwait(false);
            if (envelope is not { Kind: EnvelopeKind.Event, Method: ToolHostMethods.WorkspaceProgress })
            {
                return envelope;
            }

            Progressed?.Invoke(IpcBody.Decode<WorkspaceProgressBody>(envelope.Body));
        }
    }

    /// <summary>Waits for <paramref name="work"/>; ends the job and fails when it takes longer than <paramref name="limit"/>.</summary>
    private async Task<T> WithinAsync<T>(Task<T> work, TimeSpan limit, string what)
    {
        using var finished = new CancellationTokenSource();
        try
        {
            if (await Task.WhenAny(work, Task.Delay(limit, _time, finished.Token)).ConfigureAwait(false) == work)
            {
                return await work.ConfigureAwait(false);
            }

            await StopAsync(work).ConfigureAwait(false);
            throw new ToolException(ErrorCodes.ToolHostFailed, $"The tool host did not {what} in time and was stopped.");
        }
        finally
        {
            await finished.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Ends the job, which closes the pipes, and waits for the read that was pending on them to end.</summary>
    private async Task StopAsync(Task pending)
    {
        Task disposal = DisposeAsync().AsTask();
        // A containment implementation is expected to end its tree, but a failed cleanup must not turn a bounded
        // tool call into an unbounded turn.  DisposeAsync closes the channel before it can wait, so the pending read
        // is released even if the remaining cleanup is unhealthy.  The connection is already marked disposed and
        // will never be reused; observe the eventual cleanup failure rather than leaving it unobserved.
        if (await Task.WhenAny(disposal, Task.Delay(CancelGrace, _time)).ConfigureAwait(false) != disposal)
        {
            _ = disposal.ContinueWith(
                static completed => _ = completed.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return;
        }

        await disposal.ConfigureAwait(false);
        try
        {
            await pending.ConfigureAwait(false);
        }
        catch (Ag1Exception)
        {
            // The read ended because the channel was closed under it, as intended.
        }
    }
}
