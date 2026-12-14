using System.IO.Pipes;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Host.Tests.ToolHosts.Support;
using Ag1.Host.ToolHosts;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.ToolHosts;

/// <summary>
/// A tool host's start (plan revision 100, design notes C44): one the Host has just launched has 30 s for its
/// hello, its process's start included, and is taken past §7.5's 5 s; one that never says hello is ended at the 30 s, and the call
/// that needed it fails as before. The clock is the test's own.
/// </summary>
public sealed class ToolHostStartTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tool_host_that_takes_longer_than_the_hellos_five_seconds_to_start_is_taken()
    {
        var time = new FakeTimeProvider(TestClock.Start);
        var launcher = new PipedLauncher();
        Task<ToolHostConnection> starting = StartAsync(launcher, time);

        time.Advance(IpcProtocol.HelloTimeout + TimeSpan.FromSeconds(1));
        await launcher.Process!.HandshakeAsync();
        await using ToolHostConnection connection = await starting;

        Assert.False(connection.HasExited);
    }

    [Fact]
    public async Task A_tool_host_that_never_says_hello_is_ended_at_its_start_limit()
    {
        var time = new FakeTimeProvider(TestClock.Start);
        await using var silent = new SilentProcess();
        Task<ToolHostConnection> starting = StartAsync(new OneLauncher(silent), time);

        time.Advance(IpcProtocol.ToolHostStartTimeout);

        ToolException failed = await Assert.ThrowsAsync<ToolException>(() => starting);
        Assert.Equal(ErrorCodes.ToolHostFailed, failed.Code);
        Assert.True(silent.Completion.IsCompleted);
    }

    private static Task<ToolHostConnection> StartAsync(IContainmentLauncher launcher, TimeProvider time) =>
        ToolHostConnection.StartAsync(
            launcher,
            new LaunchRequest(ContainmentTier.ReadOnly, new WorkspaceId(0x44), new SessionId(0x44), "ag1s-toolhost.exe", [], 60_000),
            new SeededRandomSource(44),
            time,
            "test-host",
            egress: null,
            Ct);

    /// <summary>Hands out one process.</summary>
    private sealed class OneLauncher(IContainedProcess process) : IContainmentLauncher
    {
        public ValueTask<IContainedProcess> LaunchAsync(LaunchRequest request, CancellationToken cancellationToken) => ValueTask.FromResult(process);
    }

    /// <summary>
    /// A process that never writes: its output is a real anonymous pipe, so that, as a contained process's, a read ends when the
    /// process is ended and its end of the pipe is closed.
    /// </summary>
    private sealed class SilentProcess : IContainedProcess
    {
        private readonly AnonymousPipeServerStream _output = new(PipeDirection.In);
        private readonly AnonymousPipeClientStream _writer;
        private readonly TaskCompletionSource<ContainedExit> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public SilentProcess() => _writer = new AnonymousPipeClientStream(PipeDirection.Out, _output.ClientSafePipeHandle);

        public LaunchReceipt Receipt { get; } = new(
            1,
            JobLimits.For(ResourceCaps.DefaultFor(ContainmentTier.ReadOnly)),
            new TokenFacts(IsAppContainer: true, "S-1-15-2-1", [], InJob: true, IsElevated: false),
            Sha256Digest.Compute("ag1s-toolhost.exe"u8),
            "ag1s-toolhost.exe");

        public Stream StandardInput { get; } = Stream.Null;

        public Stream StandardOutput => _output;

        public Stream StandardError { get; } = new MemoryStream([], writable: false);

        public Task<ContainedExit> Completion => _exit.Task;

        public async ValueTask DisposeAsync()
        {
            await _writer.DisposeAsync();
            await _output.DisposeAsync();
            _exit.TrySetResult(new ContainedExit(1, TimedOut: false, PeakJobMemoryBytes: 0, TotalProcesses: 1));
        }
    }
}
