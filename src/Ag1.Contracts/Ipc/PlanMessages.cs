using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// <c>plan.read</c> (plan revision 81, row D-P6-11; design notes C26): one plan submitted for a session's
/// goal, from the blob its <c>goal.plan_submitted</c> names. Read-only, and open to <c>automation</c>.
/// </summary>
/// <param name="SessionId">The session.</param>
/// <param name="PlanId">The plan.</param>
public sealed record PlanReadBody(SessionId SessionId, PlanId PlanId);

/// <summary>The response of <c>plan.read</c>. Every text is the model's and never trusted.</summary>
/// <param name="PlanId">The plan.</param>
/// <param name="Title">Its title.</param>
/// <param name="Steps">Its steps, in order.</param>
/// <param name="Risks">The risks it names.</param>
/// <param name="Verification">How its result will be verified.</param>
/// <param name="State">One of <see cref="PlanStates"/>.</param>
/// <param name="Reason">Why it was rejected, when the journal records a reason.</param>
/// <param name="Decisions">
/// The decisions its steps share, <c>D1: text</c> each (2026-12-10); null for a plan submitted before plans were drafted. A drafted
/// plan's step reads <c>S1: text</c> with what it produces, its check, what it is after and the lines of the specification it cites;
/// a step cancelled in a revision ends with <c>cancelled: why</c>.
/// </param>
/// <param name="Version">
/// The plan's version as the goal works it (2026-12-11): 2 for its first revision and one more for each after; null while it has none,
/// when the text is the one the owner accepted.
/// </param>
/// <param name="Revised">Why the latest revision changed it, in the model's words; null while it has none.</param>
/// <param name="Checks">
/// The last run of each step's check, <c>S1: passed</c> or <c>S1: failed</c>, in the order they last ran; null for a plan none of
/// whose checks ran. A passed check is not yet a done step: a step is done only while its products are as that run found them.
/// </param>
public sealed record PlanBody(PlanId PlanId, string Title, IReadOnlyList<string> Steps, IReadOnlyList<string> Risks, IReadOnlyList<string> Verification, string State, string? Reason = null, IReadOnlyList<string>? Decisions = null, int? Version = null, string? Revised = null, IReadOnlyList<string>? Checks = null);

/// <summary>Where a plan stands, as the session's stream records it (C26).</summary>
public static class PlanStates
{
    /// <summary>It waits for the owner's answer.</summary>
    public const string Submitted = "submitted";

    /// <summary>The owner accepted it.</summary>
    public const string Accepted = "accepted";

    /// <summary>It was rejected, or could not be put to the owner.</summary>
    public const string Rejected = "rejected";
}

/// <summary>The bounds of <c>plan.read</c> (C26): the tool's own, so that a plan reads as the approver was shown it.</summary>
public static class PlanLimits
{
    /// <summary>The most steps.</summary>
    public const int MaxSteps = 50;

    /// <summary>The most risks, and the most verification lines.</summary>
    public const int MaxNotes = 20;
}
