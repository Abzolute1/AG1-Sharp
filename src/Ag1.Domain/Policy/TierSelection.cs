using Ag1.Domain.Containment;

namespace Ag1.Domain.Policy;

/// <summary>
/// Chooses the tier a tool runs in from its declared effect, the session mode and the goal phase
/// (design spec §6.3). The model cannot name a tier, and nothing here looks at an argument.
/// </summary>
public static class TierSelection
{
    /// <summary>
    /// The tier for a tool with <paramref name="effect"/> whose lowest tier is <paramref name="minTier"/>. A tool
    /// that executes commands runs without write access while the session is read-only or the goal is being
    /// planned, and with it otherwise; every other tool runs in its lowest tier.
    /// </summary>
    public static ContainmentTier For(ToolEffect effect, ContainmentTier minTier, SessionMode mode, GoalPhase phase)
    {
        if (effect != ToolEffect.Execute || minTier >= ContainmentTier.Write)
        {
            return minTier;
        }

        return mode == SessionMode.ReadOnly || phase == GoalPhase.Planning ? minTier : ContainmentTier.Write;
    }
}
