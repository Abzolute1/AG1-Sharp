using Ag1.Cli.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s usage</c> and <c>ag1s usage limit</c> (the cost meter of 2026-12-03): a plain table per session, day or model whose costs
/// are exact where the price is known and say "no price" where it is not, never "$0.00"; and the spend limits, none until set.
/// </summary>
public sealed class UsageCommandsTests
{
    private static readonly UsageLimitsBody NoLimits = new("USD", new UsageCostBody("USD", "0.00", 0), 0);

    [Fact]
    public void A_table_shows_exact_costs_subagents_beneath_their_session_and_no_price_for_a_model_without_one()
    {
        var priced = new UsageTotalBody(2, 1_000, 4_000, 7_000, 1_186, 1_024, [new UsageCostBody("USD", "0.007051", 7_051_000_000)], 0, 0, false);
        var unpriced = new UsageTotalBody(1, 900, 0, 0, 40, 0, [], 1, 0, false);
        var both = new UsageTotalBody(3, 1_900, 4_000, 7_000, 1_226, 1_024, priced.Costs, 1, 0, false);
        var usage = new UsageBody(
            "2026-12-01",
            "2026-12-03",
            both,
            [new UsageSessionBody(new SessionId(1), priced, priced, [new UsageSubagentBody(new SessionId(2), unpriced)])],
            [],
            [],
            NoLimits);

        string[] lines = [.. UsageCommands.Lines(usage, "session")];

        Assert.Equal("Usage from 2026-12-01 to 2026-12-03", lines[0]);
        Assert.Contains("$0.007051", lines[2], StringComparison.Ordinal);
        Assert.Contains("subagent", lines[3], StringComparison.Ordinal);
        Assert.EndsWith("no price", lines[3], StringComparison.Ordinal);
        Assert.EndsWith("$0.007051 + no price", lines[4], StringComparison.Ordinal);
        Assert.Contains(lines, static line => line.StartsWith("1 request(s) went to a model with no known price", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, static line => line.Contains("$0.00 ", StringComparison.Ordinal) || line.EndsWith("$0.00", StringComparison.Ordinal));
        Assert.Equal("Spend limits: per session none, per day none. Today so far: $0.00.", lines[^1]);
    }

    [Fact]
    public void A_bounded_cost_says_at_most_and_a_free_model_says_free()
    {
        Assert.Equal("at most $0.42", UsageCommands.Cost(new UsageTotalBody(1, 1, 0, 0, 1, 0, [new UsageCostBody("USD", "0.42", 420_000_000_000)], 0, 0, true)));
        Assert.Equal("free", UsageCommands.Cost(new UsageTotalBody(1, 1, 0, 0, 1, 0, [], 0, 1, false)));
    }

    [Fact]
    public async Task The_owner_reads_usage_and_sets_and_removes_a_spend_limit()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int read, ScriptedTerminal shown) = await AgAsync(bench, "usage", "--by", "day");
        (int set, ScriptedTerminal setting) = await AgAsync(bench, "usage", "limit", "--session", "5", "--day", "20.50");
        (int removed, ScriptedTerminal removing) = await AgAsync(bench, "usage", "limit", "--no-day-limit");

        Assert.True((read, set, removed) == (0, 0, 0), string.Join(" | ", [.. shown.Errors, .. setting.Errors, .. removing.Errors]));
        Assert.Contains("Spend limits: per session none, per day none.", shown.Output, StringComparison.Ordinal);
        Assert.Contains("Spend limits: per session $5.00, per day $20.50.", setting.Output, StringComparison.Ordinal);
        Assert.Contains("Spend limits: per session $5.00, per day none.", removing.Output, StringComparison.Ordinal);
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
