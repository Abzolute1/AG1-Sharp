using System.IO.Pipelines;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Testing;

namespace Ag1.Host.Tests.ToolHosts.Support;

/// <summary>
/// A contained process that is the test itself: the Host's connection reads and writes two in-memory pipes, and
/// the test plays the tool host at their other ends, frame by frame.
/// </summary>
internal sealed class PipedProcess : IContainedProcess
{
    private readonly Pipe _toChild = new();
    private readonly Pipe _fromChild = new();
    private readonly Stream _childIn;
    private readonly Stream _childOut;
    private readonly Task? _disposeWait;
    private readonly TaskCompletionSource _disposeStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<ContainedExit> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public PipedProcess(LaunchRequest request, Task? disposeWait = null)
    {
        Request = request;
        _disposeWait = disposeWait;
        StandardInput = _toChild.Writer.AsStream();
        StandardOutput = _fromChild.Reader.AsStream();
        _childIn = _toChild.Reader.AsStream();
        _childOut = _fromChild.Writer.AsStream();
        Receipt = new LaunchReceipt(
            1,
            JobLimits.For(ResourceCaps.DefaultFor(request.Tier)),
            new TokenFacts(IsAppContainer: true, "S-1-15-2-1", [], InJob: true, IsElevated: false),
            Sha256Digest.Compute(Encoding.UTF8.GetBytes(request.Executable)),
            request.Executable);
    }

    /// <summary>The request the process was launched with.</summary>
    public LaunchRequest Request { get; }

    /// <inheritdoc />
    public LaunchReceipt Receipt { get; }

    /// <inheritdoc />
    public Stream StandardInput { get; }

    /// <inheritdoc />
    public Stream StandardOutput { get; }

    /// <inheritdoc />
    public Stream StandardError { get; } = new MemoryStream([], writable: false);

    /// <inheritdoc />
    public Task<ContainedExit> Completion => _exit.Task;

    /// <summary>Completes when disposal of this contained process starts.</summary>
    public Task DisposalStarted => _disposeStarted.Task;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The tool host's part of the handshake: its hello, then the Host's hello and acknowledgement.</summary>
    public async Task HandshakeAsync()
    {
        await SendAsync(Handshake.CreateHello(0, IpcProtocol.ToolHostRole, "test-tool-host", new SeededRandomSource(11)));
        _ = Handshake.ReadHello(await ReceiveAsync());
        _ = Handshake.ReadHelloAck(await ReceiveAsync());
    }

    /// <summary>Writes one frame as the tool host.</summary>
    public async Task SendAsync(Envelope envelope)
    {
        await FrameCodec.WriteFrameAsync(_childOut, EnvelopeCodec.Encode(envelope), Ct);
        await _childOut.FlushAsync(Ct);
    }

    /// <summary>Reads the next frame the Host wrote.</summary>
    public async Task<Envelope> ReceiveAsync() =>
        await FrameCodec.ReadFrameAsync(_childIn, Ct) is { } payload
            ? EnvelopeCodec.Decode(payload)
            : throw new InvalidOperationException("The Host closed the channel.");

    /// <summary>Ends the process, as the job does: both pipes close.</summary>
    public async ValueTask DisposeAsync()
    {
        _disposeStarted.TrySetResult();
        if (_disposeWait is not null)
        {
            await _disposeWait.ConfigureAwait(false);
            return;
        }

        await _childOut.DisposeAsync();
        await _childIn.DisposeAsync();
        _exit.TrySetResult(new ContainedExit(0, TimedOut: false, PeakJobMemoryBytes: 0, TotalProcesses: 1));
    }
}
