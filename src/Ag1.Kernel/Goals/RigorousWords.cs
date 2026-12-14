using Ag1.Contracts.Events;

namespace Ag1.Kernel.Goals;

/// <summary>
/// What the goal section tells the model of a rigorous goal (2026-12-10): which strength checks it pinned and what they ask, or that none
/// applies to the workspace's verifiers, and the independent review it pinned. Nothing for a goal that is not rigorous, whose section is
/// what it was.
/// </summary>
internal static class RigorousWords
{
    /// <summary>The line of the goal section for <paramref name="started"/>; null for a goal that is not rigorous.</summary>
    public static string? Line(GoalStarted started) =>
        started.Rigorous != true ? null
        : Strength(started) + (started.Verifiers.Any(static verifier => verifier.Kind == VerifierKind.Review)
            ? "; then, once every other check passes, check {\"kind\":\"review\"} has a reviewer of its own compare the work with this goal, and passes only when none of its findings stands"
            : string.Empty);

    private static string Strength(GoalStarted started) =>
        started.Verifiers.Where(static verifier => verifier.Kind == VerifierKind.Strength).Select(static verifier => verifier.VerifierId).ToList() is { Count: > 0 } strength
            ? "rigorous: " + string.Join(", ", strength) + " runs the tests in a copy of the project once unchanged and once for each small change of a source line,"
                + " and passes only when they catch at least 9 in 10 of at least 20 changes; for each change it reports as not noticed, add or strengthen a test that fails for it"
            : "rigorous: no strength check applies to this workspace's verifiers (only node has one), so this goal is judged by its other verifiers alone";
}
