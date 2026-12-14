using Ag1.Domain.Policy;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;

namespace Ag1.Kernel.Tests.Sessions;

/// <summary>design spec §7.6: the one policy document lives in the journal; a change that changes nothing writes nothing.</summary>
public sealed class PolicyStoreTests
{
    private static readonly PolicyRule Docs = new("write", [new ArgumentPredicate("path", PredicateKind.Prefix, "docs/")]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_policy_starts_as_the_default_and_keeps_every_change()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();

        PolicyDocument initial = await PolicyStore.ReadAsync(bench.Reader, Ct);
        PolicyDocument withRule = await PolicyStore.AddRuleAsync(bench.Writer, bench.Reader, bench.Journal.Ids, Docs, Ct);
        PolicyDocument autonomous = await PolicyStore.SetModeAsync(bench.Writer, bench.Reader, bench.Journal.Ids, SessionMode.Autonomous, Ct);
        PolicyDocument read = await PolicyStore.ReadAsync(bench.Reader, Ct);

        Assert.Equal(PolicyDocument.Default.Revision, initial.Revision);
        Assert.Equal([Docs], withRule.Rules);
        Assert.Equal((SessionMode.Autonomous, autonomous.Revision), (read.Mode, read.Revision));
        Assert.Equal([Docs], read.Rules);
        Assert.NotEqual(initial.Revision, read.Revision);
    }

    [Fact]
    public async Task A_change_that_changes_nothing_writes_nothing()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        await PolicyStore.AddRuleAsync(bench.Writer, bench.Reader, bench.Journal.Ids, Docs, Ct);
        long before = (await bench.Reader.GetStatisticsAsync(Ct)).Events;

        await PolicyStore.AddRuleAsync(bench.Writer, bench.Reader, bench.Journal.Ids, Docs, Ct);
        await PolicyStore.SetModeAsync(bench.Writer, bench.Reader, bench.Journal.Ids, SessionMode.Interactive, Ct);
        await PolicyStore.RemoveRuleAsync(bench.Writer, bench.Reader, bench.Journal.Ids, new PolicyRule("shell", []), Ct);

        Assert.Equal(before, (await bench.Reader.GetStatisticsAsync(Ct)).Events);
    }

    [Fact]
    public async Task Removing_a_rule_leads_back_to_the_revision_before_it()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        await PolicyStore.AddRuleAsync(bench.Writer, bench.Reader, bench.Journal.Ids, Docs, Ct);

        PolicyDocument after = await PolicyStore.RemoveRuleAsync(bench.Writer, bench.Reader, bench.Journal.Ids, Docs, Ct);

        Assert.Empty(after.Rules);
        Assert.Equal(PolicyDocument.Default.Revision, after.Revision);
    }
}
