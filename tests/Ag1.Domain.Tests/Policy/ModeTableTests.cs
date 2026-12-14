using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// Design spec §7.6, AC-3.04: every cell of the mode table. No fixed rule is in play here: the session is not
/// tainted, somebody is there to answer, there is no goal, and the tier is not the network or host-control tier.
/// </summary>
public sealed class ModeTableTests
{
    public static TheoryData<ToolEffect, ContainmentTier, SessionMode, string> Cells => new()
    {
        { ToolEffect.Read, ContainmentTier.ReadOnly, SessionMode.Interactive, "Allow" },
        { ToolEffect.Read, ContainmentTier.ReadOnly, SessionMode.Autonomous, "Allow" },
        { ToolEffect.Read, ContainmentTier.ReadOnly, SessionMode.ReadOnly, "Allow" },
        { ToolEffect.StateOnly, ContainmentTier.None, SessionMode.Interactive, "Allow" },
        { ToolEffect.StateOnly, ContainmentTier.None, SessionMode.Autonomous, "Allow" },
        { ToolEffect.StateOnly, ContainmentTier.None, SessionMode.ReadOnly, "Allow" },
        { ToolEffect.WriteWorkspace, ContainmentTier.Write, SessionMode.Interactive, "Ask:ModeRequiresApproval" },
        { ToolEffect.WriteWorkspace, ContainmentTier.Write, SessionMode.Autonomous, "Allow" },
        { ToolEffect.WriteWorkspace, ContainmentTier.Write, SessionMode.ReadOnly, "Deny:ReadOnlyMode" },
        { ToolEffect.Execute, ContainmentTier.ReadOnly, SessionMode.Interactive, "Allow" },
        { ToolEffect.Execute, ContainmentTier.ReadOnly, SessionMode.Autonomous, "Allow" },
        { ToolEffect.Execute, ContainmentTier.ReadOnly, SessionMode.ReadOnly, "Allow" },
        { ToolEffect.Execute, ContainmentTier.Write, SessionMode.Interactive, "Ask:ModeRequiresApproval" },
        { ToolEffect.Execute, ContainmentTier.Write, SessionMode.Autonomous, "Allow" },
        { ToolEffect.Execute, ContainmentTier.Write, SessionMode.ReadOnly, "Deny:ReadOnlyMode" },
        { ToolEffect.Network, ContainmentTier.None, SessionMode.Interactive, "Ask:ModeRequiresApproval" },
        { ToolEffect.Network, ContainmentTier.None, SessionMode.Autonomous, "Ask:NewNetworkOrigin" },
        { ToolEffect.Network, ContainmentTier.None, SessionMode.ReadOnly, "Deny:ReadOnlyMode" },
    };

    [Theory]
    [MemberData(nameof(Cells))]
    public void Each_cell_of_the_mode_table_decides_as_the_plan_tabulates(ToolEffect effect, ContainmentTier tier, SessionMode mode, string expected)
    {
        PolicyDecision decision = PolicyEngine.Decide(Facts.State(mode), Facts.Of(effect, tier));

        Assert.Equal(expected, Facts.Text(decision));
    }

    [Fact]
    public void An_autonomous_session_asks_about_a_network_origin_once()
    {
        PolicyState autonomous = Facts.State(SessionMode.Autonomous);

        Assert.Equal("Ask:NewNetworkOrigin", Facts.Text(PolicyEngine.Decide(autonomous, Facts.Of(ToolEffect.Network, ContainmentTier.None))));
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(autonomous, Facts.Of(ToolEffect.Network, ContainmentTier.None) with { OriginSeenThisSession = true })));
        Assert.Equal("Ask:ModeRequiresApproval", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Interactive), Facts.Of(ToolEffect.Network, ContainmentTier.None) with { OriginSeenThisSession = true })));
    }

    [Theory]
    [InlineData(ToolEffect.None)]
    [InlineData((ToolEffect)99)]
    public void An_effect_nobody_declared_is_never_allowed(ToolEffect effect)
    {
        foreach (SessionMode mode in (SessionMode[])[SessionMode.Interactive, SessionMode.Autonomous, SessionMode.ReadOnly])
        {
            Assert.Equal("Deny:UndeclaredEffect", Facts.Text(PolicyEngine.Decide(Facts.State(mode), Facts.Of(effect, ContainmentTier.Write))));
        }
    }

    [Fact]
    public void A_session_without_a_mode_is_treated_as_the_strictest()
    {
        PolicyState noMode = Facts.State(SessionMode.None);

        Assert.Equal("Deny:ReadOnlyMode", Facts.Text(PolicyEngine.Decide(noMode, Facts.Of(ToolEffect.WriteWorkspace, ContainmentTier.Write))));
        Assert.Equal("Deny:ReadOnlyMode", Facts.Text(PolicyEngine.Decide(noMode, Facts.Of(ToolEffect.Execute, ContainmentTier.Write))));
        Assert.Equal("Deny:ReadOnlyMode", Facts.Text(PolicyEngine.Decide(noMode, Facts.Of(ToolEffect.Network, ContainmentTier.None))));
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(noMode, Facts.Of(ToolEffect.Read, ContainmentTier.ReadOnly))));
    }
}
