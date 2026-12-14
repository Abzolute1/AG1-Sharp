using Ag1.Domain.Containment;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// Audit 2026-12-02, C6: a command shares its tier's job with the tool host, but not all of it. The commands run in a job
/// nested in the tool host's, with the tier's limits less the tool host's reserve (512 MiB of the read-only tier's 2 GiB),
/// so a command that reaches for what the tool host needs is refused it, and the tool host answers the next call.
/// </summary>
public sealed class CommandLimitTests
{
    /// <summary>
    /// Commits 1,600 MiB in one piece: within the read-only tier's 2 GiB once the tool host and PowerShell have theirs, and
    /// beyond the 1,536 MiB its commands may hold together.
    /// </summary>
    private const string Allocate =
        "try { $a = New-Object byte[] (1600MB); 'ALLOCATED ' + $a.Length } catch { 'REFUSED ' + $_.Exception.GetType().Name }";

    [Fact]
    public async Task A_command_cannot_take_the_memory_the_tool_host_keeps_and_the_tool_host_goes_on_serving()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await File.WriteAllTextAsync(Path.Combine(grant.RootPath, "notes.txt"), "alpha\n", TestContext.Current.CancellationToken);
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.ReadOnly);

        ToolRun big = await toolHost.Host.ExecuteAsync("shell", "{\"command\":\"" + Allocate + "\"}");
        ToolRun small = await toolHost.Host.ExecuteAsync("shell", """{"command":"$a = New-Object byte[] (256MB); 'ALLOCATED ' + $a.Length"}""");
        ToolRun read = await toolHost.Host.ExecuteAsync("read", """{"path":"notes.txt"}""");

        Assert.Contains("REFUSED", big.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.DoesNotContain("ALLOCATED", big.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Contains("ALLOCATED 268435456", small.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.None), (read.Status, read.Receipt.Effect));
        Assert.False(toolHost.Completion.IsCompleted);
    }
}
