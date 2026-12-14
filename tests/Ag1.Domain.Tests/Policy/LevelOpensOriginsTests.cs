using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// Which network calls the access level opens by itself (2026-12-03), so that the Host's egress lets them reach the origins their
/// arguments name without an approval or an entry in the policy's egress list: what the mode table allows unasked, and nothing a
/// user rule let through.
/// </summary>
public sealed class LevelOpensOriginsTests
{
    [Theory]
    [InlineData(SessionMode.Standard, "web_search", false, true)]
    [InlineData(SessionMode.Standard, "web_fetch", true, true)]
    [InlineData(SessionMode.Standard, "web_fetch", false, true)]
    [InlineData(SessionMode.Standard, "network_tool", false, false)]
    [InlineData(SessionMode.Standard, "network_tool", true, false)]
    [InlineData(SessionMode.FullAccess, "web_fetch", false, true)]
    [InlineData(SessionMode.Autonomous, "web_fetch", true, false)]
    [InlineData(SessionMode.Autonomous, "web_search", false, false)]
    [InlineData(SessionMode.Interactive, "web_search", false, false)]
    [InlineData(SessionMode.ReadOnly, "web_search", false, false)]
    public void The_mode_table_alone_opens_a_network_calls_origins(SessionMode mode, string tool, bool siteAllowed, bool opened)
    {
        ActionFacts facts = Facts.Of(ToolEffect.Network, ContainmentTier.WriteNet, tool) with { Egress = true, OriginSeenThisSession = siteAllowed };

        Assert.Equal(opened, AccessLevels.OpensOrigins(Facts.State(mode), facts));
    }

    [Fact]
    public void A_user_rule_that_lets_a_network_call_through_does_not_open_its_origins()
    {
        // The rule turns the mode table's question into permission; the destination still has to be on the egress list. A web fetch
        // needs no rule in Standard since the owner's word of 2026-12-03, so another network tool shows it.
        var rule = new PolicyRule("network_tool", []);
        PolicyState state = Facts.State(SessionMode.Standard) with { Rules = [rule] };
        ActionFacts facts = Facts.Of(ToolEffect.Network, ContainmentTier.None, "network_tool") with { Egress = true };

        Assert.IsType<PolicyDecision.Allow>(PolicyEngine.Decide(state, facts), exactMatch: false);
        Assert.False(AccessLevels.OpensOrigins(state, facts));
    }

    [Fact]
    public void A_call_without_a_network_effect_opens_nothing()
    {
        ActionFacts facts = Facts.Of(ToolEffect.Execute, ContainmentTier.Write, "shell");

        Assert.False(AccessLevels.OpensOrigins(Facts.State(SessionMode.FullAccess), facts));
    }
}
