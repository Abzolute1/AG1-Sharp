using System.Diagnostics;
using Ag1.Domain.Containment;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing;
using Ag1.ToolHost.Tests.Support;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// Design spec §10.6 for the tool host (P8 brief step 1; plan revision 122, design notes H1): "<c>read</c>
/// of a 4 KiB file, Host → ToolHost → Host: median ≤ 30 ms over 50 calls, warm tool host" and "idle working set: ToolHost ≤ 60
/// MB". The native tool host in T1, called over its pipe as the Host calls it; its working set read after the 50 calls.
/// </summary>
[Collection(SerialTiming.Name)]
[Trait(SerialTiming.Trait, SerialTiming.Budget)]
public sealed class ReadBudgetTests
{
    private const int Calls = 50;
    private const double MedianLimitMs = 30;
    private const long WorkingSetLimitBytes = 60L * 1024 * 1024;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Fifty_warm_reads_of_four_kib_have_a_median_of_at_most_30_ms_and_the_tool_host_stays_within_60_mb()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await File.WriteAllTextAsync(Path.Combine(grant.RootPath, "page.txt"), string.Concat(Enumerable.Repeat(new string('x', 63) + "\n", 64)), Ct);
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.ReadOnly);
        for (int warm = 0; warm < 3; warm++)
        {
            _ = await toolHost.Host.ExecuteAsync("read", """{"path":"page.txt"}""");
        }

        double[] milliseconds = new double[Calls];
        for (int index = 0; index < Calls; index++)
        {
            long started = TimeProvider.System.GetTimestamp();
            ToolRun read = await toolHost.Host.ExecuteAsync("read", """{"path":"page.txt"}""");
            milliseconds[index] = TimeProvider.System.GetElapsedTime(started).TotalMilliseconds;
            Assert.Equal(ToolStatus.Succeeded, read.Status);
        }

        Array.Sort(milliseconds);
        double median = milliseconds[Calls / 2];
        using Process process = Process.GetProcessById(toolHost.Pid);
        long workingSet = process.WorkingSet64;
        PerfRecord.Write(PerfRecord.P8File, "toolhost_read_4kib_median_ms", median);
        PerfRecord.Write(PerfRecord.P8File, "toolhost_working_set_mb", workingSet / 1024.0 / 1024.0);
        Assert.True(median <= MedianLimitMs, $"median {median:F2} ms");
        Assert.True(workingSet <= WorkingSetLimitBytes, $"working set {workingSet / 1024.0 / 1024.0:F1} MB");
    }
}
