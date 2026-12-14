using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.Policy;

/// <summary>Short ways to write a policy state, an action's facts and a decision in a table.</summary>
internal static class Facts
{
    /// <summary>A state in which no fixed rule is in play: not tainted, somebody to ask, no reserved budget, no rules.</summary>
    public static PolicyState State(SessionMode mode) =>
        new(mode, Tainted: false, PresenterAttached: true, OnlyVerificationRemains: false, Rules: []);

    /// <summary>An action with the given effect and tier and nothing else of note.</summary>
    public static ActionFacts Of(ToolEffect effect, ContainmentTier tier, string tool = "tool") =>
        new(tool, effect, tier, Egress: false, DurableState.None, GoalPhase.None, VerificationClass: false, OriginSeenThisSession: false, new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>A decision as text: <c>Allow</c>, <c>Ask:&lt;reason&gt;</c> or <c>Deny:&lt;reason&gt;</c>.</summary>
    public static string Text(PolicyDecision decision) => decision switch
    {
        PolicyDecision.Allow => "Allow",
        PolicyDecision.Ask ask => $"Ask:{ask.Reason}",
        PolicyDecision.Deny deny => $"Deny:{deny.Reason}",
        _ => throw new ArgumentOutOfRangeException(nameof(decision)),
    };
}
