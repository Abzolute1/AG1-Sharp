using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Tests.Policy;
using Ag1.Testing;

namespace Ag1.Domain.Tests.Perf;

/// <summary>
/// Design spec §10.6, "Policy decision: p99 ≤ 1 ms over 10,000 decisions" (P8 brief step 1; plan revision 122,
/// design notes H1): each decision timed alone, over a policy of 64 rules with predicates, in a tainted
/// session, the actions cycling through every effect, so that the fixed rules, the mode table and the rules are all walked.
/// </summary>
[Collection(SerialTiming.Name)]
[Trait(SerialTiming.Trait, SerialTiming.Budget)]
public sealed class PolicyBudgetTests
{
    private const int Decisions = 10_000;

    [Fact]
    public void The_99th_percentile_of_ten_thousand_decisions_is_at_most_a_millisecond()
    {
        PolicyRule[] rules = [.. Enumerable.Range(0, 64).Select(static index => new PolicyRule("tool" + index, [new ArgumentPredicate("path", PredicateKind.Prefix, "docs/" + index + "/")]))];
        var state = new PolicyState(SessionMode.Autonomous, Tainted: true, PresenterAttached: true, OnlyVerificationRemains: false, rules);
        ToolEffect[] effects = [ToolEffect.Read, ToolEffect.WriteWorkspace, ToolEffect.Execute, ToolEffect.Network, ToolEffect.StateOnly];
        ActionFacts[] actions =
        [
            .. effects.Select(static (effect, index) => Facts.Of(effect, ContainmentTier.Write, "tool" + (index * 13)) with
            {
                RuleArguments = new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = "docs/" + (index * 13) + "/a.md" },
                Egress = effect == ToolEffect.Network,
            }),
        ];
        double[] milliseconds = new double[Decisions];
        int asked = 0;

        for (int index = 0; index < Decisions; index++)
        {
            long started = TimeProvider.System.GetTimestamp();
            PolicyDecision decision = PolicyEngine.Decide(state, actions[index % actions.Length]);
            milliseconds[index] = TimeProvider.System.GetElapsedTime(started).TotalMilliseconds;
            asked += decision is PolicyDecision.Ask ? 1 : 0;
        }

        Array.Sort(milliseconds);
        double p99 = milliseconds[(int)(Decisions * 0.99)];
        PerfRecord.Write(PerfRecord.P8File, "policy_decision_p99_ms", p99);
        Assert.True(asked > 0, "no decision asked: the fixed rules were not walked");
        Assert.True(p99 <= 1.0, $"p99 was {p99:F4} ms (median {milliseconds[Decisions / 2]:F4} ms)");
    }
}
