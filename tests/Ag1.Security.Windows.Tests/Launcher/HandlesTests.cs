using System.Diagnostics;
using System.IO.Pipes;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec AC-2.05: a contained child inherits exactly its three pipes. The Host holds other inheritable
/// handles while it launches, and none of them arrives in the child.
/// </summary>
/// <remarks>
/// That a handle did not arrive is proven by the pipe itself. The Host keeps one end of a pipe and makes the
/// other end inheritable; after the child has started the Host closes its copy of that other end. If the child
/// had inherited it the pipe would still have two ends; if it did not, the Host's end sees the pipe break.
/// </remarks>
[Collection(InheritableHandles.Name)]
public sealed class HandlesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_three_standard_handles_of_a_contained_child_are_its_pipes()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), ProbeToolchain.ProbePath, "handles"));

        Assert.True(run.Exit.ExitCode == 0, run.Output + run.Error);
        Assert.Equal(["STANDARD in FILE_TYPE_PIPE", "STANDARD out FILE_TYPE_PIPE", "STANDARD err FILE_TYPE_PIPE"], run.Lines);
    }

    [Fact]
    public async Task The_launcher_hands_the_system_exactly_the_three_pipe_ends_to_inherit()
    {
        var native = new InterceptingNative();
        nint[] handed = [];
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(native);
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        native.BeforeCreate = start => handed = [start.StandardInput.DangerousGetHandle(), start.StandardOutput.DangerousGetHandle(), start.StandardError.DangerousGetHandle()];

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), ProbeToolchain.ProbePath, "handles"));

        // A process start names three handles and no more; they are three different, real handles.
        Assert.True(run.Exit.ExitCode == 0, run.Output + run.Error);
        Assert.Equal(3, handed.Length);
        Assert.Equal(3, handed.Distinct().Count());
        Assert.DoesNotContain(nint.Zero, handed);
        Assert.DoesNotContain((nint)(-1), handed);
    }

    [Fact]
    public async Task Inheritable_handles_of_the_host_do_not_reach_a_contained_child()
    {
        using var hostReads = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var hostWrites = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        IContainedProcess child = await fixture.Launcher.LaunchAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), ProbeToolchain.ProbePath, "hang"), Ct);
        await using (child)
        {
            using var output = new StreamReader(child.StandardOutput, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 256, leaveOpen: true);
            Assert.StartsWith("PID ", await output.ReadLineAsync(Ct), StringComparison.Ordinal);
            hostReads.DisposeLocalCopyOfClientHandle();
            hostWrites.DisposeLocalCopyOfClientHandle();

            // The child is alive and holds whatever it inherited. Neither pipe has a second end any more.
            Assert.Equal(0, await hostReads.ReadAsync(new byte[1], Ct));
            Assert.Throws<IOException>(() => hostWrites.WriteByte(1));
        }
    }

    [Fact]
    public async Task The_same_pipes_stay_whole_when_a_child_is_started_the_ordinary_way()
    {
        // The control: without an explicit handle list an inheritable handle does reach the child, so the pipes
        // keep their second end for as long as the child lives. This is what the launcher's handle list prevents.
        using var hostReads = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var hostWrites = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var start = new ProcessStartInfo(ProbeToolchain.ProbePath, ["hang"])
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };

        using Process child = Process.Start(start)!;
        try
        {
            Assert.StartsWith("PID ", await child.StandardOutput.ReadLineAsync(Ct), StringComparison.Ordinal);
            hostReads.DisposeLocalCopyOfClientHandle();
            hostWrites.DisposeLocalCopyOfClientHandle();

            hostWrites.WriteByte(1);
            Task<int> read = hostReads.ReadAsync(new byte[1], Ct).AsTask();
            Assert.False(read.IsCompleted);
        }
        finally
        {
            child.Kill();
            await child.WaitForExitAsync(Ct);
        }

        // With the child gone the inherited ends are gone too, and the read ends.
        Assert.Equal(0, await hostReads.ReadAsync(new byte[1], Ct));
    }
}
