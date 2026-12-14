using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// Design spec §6.3, P3.4 contract 8: the tier follows from the tool's declared effect, the session mode and
/// the goal phase, and from nothing else.
/// </summary>
public sealed class TierSelectionTests
{
    [Theory]
    [InlineData(SessionMode.Interactive, GoalPhase.None, ContainmentTier.Write)]
    [InlineData(SessionMode.Autonomous, GoalPhase.None, ContainmentTier.Write)]
    [InlineData(SessionMode.Autonomous, GoalPhase.Executing, ContainmentTier.Write)]
    [InlineData(SessionMode.ReadOnly, GoalPhase.None, ContainmentTier.ReadOnly)]
    [InlineData(SessionMode.ReadOnly, GoalPhase.Executing, ContainmentTier.ReadOnly)]
    [InlineData(SessionMode.Interactive, GoalPhase.Planning, ContainmentTier.ReadOnly)]
    [InlineData(SessionMode.Autonomous, GoalPhase.Planning, ContainmentTier.ReadOnly)]
    public void A_command_runs_without_write_access_exactly_when_the_session_is_read_only_or_planning(SessionMode mode, GoalPhase phase, ContainmentTier expected) =>
        Assert.Equal(expected, TierSelection.For(ToolEffect.Execute, ContainmentTier.ReadOnly, mode, phase));

    [Fact]
    public void Every_other_tool_runs_in_its_lowest_tier_whatever_the_mode_and_phase()
    {
        ToolEffect[] effects = [ToolEffect.Read, ToolEffect.StateOnly, ToolEffect.WriteWorkspace, ToolEffect.Network, ToolEffect.HostControl];
        ContainmentTier[] tiers = [ContainmentTier.ReadOnly, ContainmentTier.Write, ContainmentTier.WriteNet, ContainmentTier.HostControl];

        foreach (ToolEffect effect in effects)
        {
            foreach (ContainmentTier tier in tiers)
            {
                foreach (SessionMode mode in Enum.GetValues<SessionMode>())
                {
                    foreach (GoalPhase phase in Enum.GetValues<GoalPhase>())
                    {
                        Assert.Equal(tier, TierSelection.For(effect, tier, mode, phase));
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(ContainmentTier.Write)]
    [InlineData(ContainmentTier.WriteNet)]
    [InlineData(ContainmentTier.HostControl)]
    public void A_command_whose_lowest_tier_can_already_write_is_never_lowered(ContainmentTier minTier)
    {
        Assert.Equal(minTier, TierSelection.For(ToolEffect.Execute, minTier, SessionMode.ReadOnly, GoalPhase.Planning));
        Assert.Equal(minTier, TierSelection.For(ToolEffect.Execute, minTier, SessionMode.Autonomous, GoalPhase.Executing));
    }
}
