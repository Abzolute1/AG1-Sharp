using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing;

namespace Ag1.Security.Windows.Tests.Perf;

/// <summary>
/// Design spec §10.6, "Contained launch, CreateProcess to resumed (includes readback and token verification): median
/// ≤ 250 ms over 20 launches" (P8 brief step 1; plan revision 122, design notes H1): the launcher's
/// <c>LaunchAsync</c> timed from its call to its return with a resumed, verified process, in T1 and in T2, for one session.
/// One launch of each tier before the timed ones creates the session's profile, which a session pays once.
/// </summary>
[Collection(SerialTiming.Name)]
[Trait(SerialTiming.Trait, SerialTiming.Budget)]
public sealed class LaunchBudgetTests
{
    private const int Launches = 20;
    private const double MedianLimitMs = 250;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task The_median_of_twenty_contained_launches_is_at_most_250_ms(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        SessionId session = fixture.NewSession();
        LaunchRequest request = ContainmentFixture.Request(grant, tier, session, ProbeToolchain.ProbePath, "identity");
        _ = await fixture.RunAsync(request);
        double[] milliseconds = new double[Launches];

        for (int index = 0; index < Launches; index++)
        {
            long started = TimeProvider.System.GetTimestamp();
            IContainedProcess process = await fixture.Launcher.LaunchAsync(request, Ct);
            milliseconds[index] = TimeProvider.System.GetElapsedTime(started).TotalMilliseconds;
            await using (process)
            {
                process.StandardInput.Close();
                using var output = new StreamReader(process.StandardOutput);
                using var error = new StreamReader(process.StandardError);
                await Task.WhenAll(output.ReadToEndAsync(Ct), error.ReadToEndAsync(Ct));
                _ = await process.Completion;
            }

            Assert.True(process.Receipt.TokenFacts.IsAppContainer);
        }

        Array.Sort(milliseconds);
        double median = milliseconds[Launches / 2];
        PerfRecord.Write(PerfRecord.P8File, "contained_launch_median_ms_" + tier, median);
        Assert.True(median <= MedianLimitMs, $"{tier}: median {median:F1} ms (min {milliseconds[0]:F1}, max {milliseconds[^1]:F1})");
    }
}
