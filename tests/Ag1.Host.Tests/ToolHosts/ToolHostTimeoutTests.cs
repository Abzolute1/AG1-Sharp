using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Host.Tests.ToolHosts.Support;
using Ag1.Host.ToolHosts;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.ToolHosts;

/// <summary>Regression coverage for a tool host whose child is gone but whose containment cleanup never settles.</summary>
public sealed class ToolHostTimeoutTests
{
    [Fact]
    public async Task A_missing_result_does_not_pin_the_turn_when_containment_cleanup_never_finishes()
    {
        var time = new FakeTimeProvider(TestClock.Start);
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var launcher = new PipedLauncher(request => new PipedProcess(request, never.Task));
        var request = new LaunchRequest(ContainmentTier.Write, new WorkspaceId(0x51), new SessionId(0x51), "ag1s-toolhost.exe", [], 60_000);
        Task<ToolHostConnection> starting = ToolHostConnection.StartAsync(launcher, request, new SeededRandomSource(51), time, "test-host", egress: null, TestContext.Current.CancellationToken);
        await launcher.Process!.HandshakeAsync();
        await using ToolHostConnection connection = await starting;

        var call = new ToolHostCall(
            new SessionId(0x51),
            new WorkspaceId(0x51),
            ContainmentTier.Write,
            new OperationId(0x51),
            new TicketId(0x51),
            "shell",
            "{}"u8.ToArray(),
            ActionDigests.ComputeArgsDigest("shell", "{}"u8),
            Sha256Digest.Compute("action"u8),
            TimeoutMs: 1_000);

        Task<ToolHostResult> running = connection.ExecuteAsync(call, new DiscardingSink(), TestContext.Current.CancellationToken);
        _ = await launcher.Process.ReceiveAsync();

        time.Advance(TimeSpan.FromMilliseconds(call.TimeoutMs) + ToolHostConnection.ResultGrace);
        await launcher.Process.DisposalStarted.WaitAsync(TestContext.Current.CancellationToken);
        await Task.Yield();
        time.Advance(ToolHostConnection.CancelGrace);

        ToolException failed = await Assert.ThrowsAsync<ToolException>(() => running.WaitAsync(TestContext.Current.CancellationToken));
        Assert.Equal(ErrorCodes.ToolHostFailed, failed.Code);
    }
}
