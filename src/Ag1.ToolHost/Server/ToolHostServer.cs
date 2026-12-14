using System.Collections.Concurrent;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Tools;

namespace Ag1.ToolHost.Server;

/// <summary>
/// The tool host's side of the Host ↔ ToolHost channel (design spec §7.5): the handshake, then requests until
/// the Host closes the channel. A tool runs on its own task, so a cancel for it is read while it runs. Anything
/// that is not one of the four methods is answered with an error and ends the process. Since plan revision 7 the
/// tool host is also a caller: the Host's answers to its egress requests arrive here and go to the egress client,
/// each taken before the next frame is read.
/// </summary>
internal sealed class ToolHostServer : IDisposable
{
    /// <summary>The exit code after the Host closed the channel.</summary>
    public const int ExitClosed = 0;

    /// <summary>The exit code after a violation of the protocol.</summary>
    public const int ExitProtocol = 3;

    private static readonly TimeSpan HandshakeTime = TimeSpan.FromSeconds(5);

    /// <summary>How often, at most, a revision or a manifest tells the Host how far it has come (2026-12-11).</summary>
    public static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(2);

    private readonly Stream _input;
    private readonly FrameWriter _writer;
    private readonly ToolRunner _runner;
    private readonly IRandomSource _random;
    private readonly TimeProvider _time;
    private readonly string _buildId;
    private readonly ConcurrentDictionary<OperationId, CancellationTokenSource> _running = new();
    private readonly ConcurrentDictionary<Task, bool> _tasks = new();
    private readonly EgressClient _egress;

    public ToolHostServer(Stream input, Stream output, ToolRunner runner, IRandomSource random, TimeProvider time, string buildId)
    {
        _input = input;
        _writer = new FrameWriter(output);
        _runner = runner;
        _random = random;
        _time = time;
        _buildId = buildId;
        _egress = new EgressClient(_writer);
    }

    /// <summary>Serves the channel until it is closed or broken. Returns the process exit code.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await HandshakeAsync(cancellationToken).ConfigureAwait(false);
            while (await FrameCodec.ReadFrameAsync(_input, cancellationToken).ConfigureAwait(false) is { } payload)
            {
                await DispatchAsync(EnvelopeCodec.Decode(payload), cancellationToken).ConfigureAwait(false);
            }

            return ExitClosed;
        }
        catch (FrameProtocolException violation)
        {
            await SendErrorAsync(0, violation).ConfigureAwait(false);
            return ExitProtocol;
        }
        finally
        {
            await StopRunningAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Closes both directions of the channel, which the server owns.</summary>
    public void Dispose()
    {
        _input.Dispose();
        _writer.Dispose();
    }

    private async Task HandshakeAsync(CancellationToken cancellationToken)
    {
        using var limit = new CancellationTokenSource(HandshakeTime, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        await _writer.WriteAsync(Handshake.CreateHello(0, IpcProtocol.ToolHostRole, _buildId, _random), linked.Token).ConfigureAwait(false);
        Hello host = Handshake.ReadHello(await ReadAsync(linked.Token).ConfigureAwait(false));
        if (!string.Equals(host.Role, IpcProtocol.HostRole, StringComparison.Ordinal) || Handshake.NegotiateVersion(host.Versions) is null)
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The peer is not a Host that speaks this protocol version.");
        }

        _ = Handshake.ReadHelloAck(await ReadAsync(linked.Token).ConfigureAwait(false));
    }

    private async Task<Envelope> ReadAsync(CancellationToken cancellationToken)
    {
        byte[] payload = await FrameCodec.ReadFrameAsync(_input, cancellationToken).ConfigureAwait(false)
            ?? throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The channel was closed during the handshake.");
        return EnvelopeCodec.Decode(payload);
    }

    private async Task DispatchAsync(Envelope request, CancellationToken cancellationToken)
    {
        if (request is { Kind: EnvelopeKind.Event, Method: ToolHostMethods.JobStop })
        {
            // The owner's stop of a background job (plan revision 95, C39): ended here at once, and answered by nothing.
            JobTool.StopNow(IpcBody.Decode<JobStopBody>(request.Body).JobId);
            return;
        }

        if (request.Kind != EnvelopeKind.Request)
        {
            // An answer to a request of the tool host's own, or a piece of one. One that no request waits for any more is dropped.
            _egress.Accept(request);
            return;
        }

        switch (request.Method)
        {
            case ToolHostMethods.Execute:
                Start(request.Id, IpcBody.Decode<ToolExecuteBody>(request.Body));
                break;
            case ToolHostMethods.Cancel:
                if (_running.TryGetValue(IpcBody.Decode<ToolCancelBody>(request.Body).OpId, out CancellationTokenSource? running))
                {
                    await running.CancelAsync().ConfigureAwait(false);
                }

                await _writer.WriteAsync(new Envelope(EnvelopeKind.Response, request.Id, ToolHostMethods.Ack), cancellationToken).ConfigureAwait(false);
                break;
            case ToolHostMethods.WorkspaceRevision:
                WorkspaceRevisionMode mode = IpcBody.Decode<WorkspaceRevisionBody>(request.Body).Mode;
                Track(Task.Run(() => RevisionAsync(request.Id, mode, cancellationToken), cancellationToken));
                break;
            case ToolHostMethods.WorkspaceManifest:
                IReadOnlyList<string> globs = IpcBody.Decode<WorkspaceManifestBody>(request.Body).Globs;
                Track(Task.Run(() => ManifestAsync(request.Id, globs, cancellationToken), cancellationToken));
                break;
            case ToolHostMethods.Ping:
                await _writer.WriteAsync(new Envelope(EnvelopeKind.Response, request.Id, ToolHostMethods.Pong), cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new FrameProtocolException(ErrorCodes.UnknownKindOrMethod, "The method is not one a tool host has.");
        }
    }

    private void Start(ulong requestId, ToolExecuteBody call)
    {
        // Only this loop adds to the table, so the check and the addition cannot be separated by another start.
        if (_running.ContainsKey(call.OpId))
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The operation is already running.");
        }

        // The task that runs the tool owns the source from here and disposes it when the tool has ended.
        var cancel = new CancellationTokenSource();
        _running[call.OpId] = cancel;
        Track(Task.Run(() => ExecuteAsync(requestId, call, cancel)));
    }

    private async Task ExecuteAsync(ulong requestId, ToolExecuteBody call, CancellationTokenSource cancel)
    {
        try
        {
            (ToolStatus status, int? exitCode, byte[] receipt) = await _runner.RunAsync(
                call,
                (chunk, token) => _writer.WriteAsync(new Envelope(EnvelopeKind.Event, requestId, ToolHostMethods.Output, IpcBody.Encode(ToolHostMessages.ToBody(call.OpId, chunk))), token),
                cancel.Token,
                _egress).ConfigureAwait(false);
            ToolResultBody result = ToolHostMessages.ToBody(call.OpId, status, exitCode, receipt);
            await _writer.WriteAsync(new Envelope(EnvelopeKind.Response, requestId, ToolHostMethods.Result, IpcBody.Encode(result)), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _running.TryRemove(call.OpId, out _);
            cancel.Dispose();
        }
    }

    private async Task RevisionAsync(ulong requestId, WorkspaceRevisionMode mode, CancellationToken cancellationToken)
    {
        try
        {
            WorkspaceRevision revision = await RevisionCalculator.ComputeAsync(_runner.Workspace, mode, cancellationToken, Progress(requestId)).ConfigureAwait(false);
            var body = new WorkspaceRevisionResultBody(revision.Revision, revision.FileCount, revision.Bytes);
            await _writer.WriteAsync(new Envelope(EnvelopeKind.Response, requestId, ToolHostMethods.WorkspaceRevision, IpcBody.Encode(body)), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Ag1Exception failed)
        {
            await SendErrorAsync(requestId, failed).ConfigureAwait(false);
        }
    }

    private async Task ManifestAsync(ulong requestId, IReadOnlyList<string> globs, CancellationToken cancellationToken)
    {
        try
        {
            WorkspaceManifest manifest = await Revision.ManifestCalculator.ComputeAsync(_runner.Workspace, globs, cancellationToken, Progress(requestId)).ConfigureAwait(false);
            var body = new WorkspaceManifestResultBody([.. manifest.Files.Select(static file => new ManifestFileBody(file.Path, file.Sha256))], manifest.Files.Count, manifest.Bytes);
            await _writer.WriteAsync(new Envelope(EnvelopeKind.Response, requestId, ToolHostMethods.WorkspaceManifest, IpcBody.Encode(body)), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Ag1Exception failed)
        {
            await SendErrorAsync(requestId, failed).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// What tells the Host, at most every <see cref="ProgressInterval"/>, how far the reading for request <paramref name="requestId"/> has
    /// come (2026-12-11): the Host waits while it hears this, so a large workspace on a busy machine is read to its end.
    /// </summary>
    private RevisionCalculator.ReadProgress Progress(ulong requestId)
    {
        long last = _time.GetTimestamp();
        return async (files, bytes) =>
        {
            if (_time.GetElapsedTime(last) < ProgressInterval)
            {
                return;
            }

            last = _time.GetTimestamp();
            await _writer.WriteAsync(new Envelope(EnvelopeKind.Event, requestId, ToolHostMethods.WorkspaceProgress, IpcBody.Encode(new WorkspaceProgressBody(files, bytes))), CancellationToken.None).ConfigureAwait(false);
        };
    }

    private async Task SendErrorAsync(ulong id, Ag1Exception error)
    {
        try
        {
            var body = new ErrorBody(error.Code.Value, error.Message);
            await _writer.WriteAsync(new Envelope(EnvelopeKind.Error, id, Body: IpcBody.Encode(body)), CancellationToken.None).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The channel is gone; there is no one left to tell.
        }
    }

    private void Track(Task task)
    {
        _tasks.TryAdd(task, true);
        _ = task.ContinueWith(done => _tasks.TryRemove(done, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Stops every tool that is still running when the channel ends, and waits for them.</summary>
    private async Task StopRunningAsync()
    {
        foreach (CancellationTokenSource running in _running.Values)
        {
            try
            {
                await running.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // The tool ended on its own between the snapshot and the cancel.
            }
        }

        try
        {
            await Task.WhenAll(_tasks.Keys).ConfigureAwait(false);
        }
        catch (Exception ended) when (ended is IOException or OperationCanceledException or Ag1Exception)
        {
            // A tool could not report to a channel that has closed.
        }
    }
}
