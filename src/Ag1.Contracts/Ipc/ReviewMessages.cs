using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// <c>review.read</c> (plan revision 84, row D-P6-14; design notes C29): what waits for the owner's review of a
/// session's goal, as the Host's question about it is built. Read-only, and open to <c>automation</c>.
/// </summary>
/// <param name="SessionId">The session.</param>
public sealed record ReviewReadBody(SessionId SessionId);

/// <summary>The response of <c>review.read</c>; every text from the model is cut and never trusted.</summary>
/// <param name="Waiting">Whether the session's active goal waits for the owner's review; nothing else is given when not.</param>
/// <param name="Objective">The goal's objective.</param>
/// <param name="Reasons">Why it needs the review, in the Host's words.</param>
/// <param name="Verifiers">Each pinned verifier with its latest receipt of the goal, for example <c>dotnet-test: passed (vrf_…)</c>.</param>
/// <param name="SourceRevision">The source revision the review was computed at.</param>
/// <param name="ChangedPaths">The changed paths, at most <see cref="ReviewLimits.MaxPaths"/>.</param>
/// <param name="MorePaths">How many more paths changed than <paramref name="ChangedPaths"/> lists.</param>
/// <param name="Summary">The model's own account of the work, not verified; absent when it gave none.</param>
public sealed record ReviewBody(
    bool Waiting,
    string Objective = "",
    IReadOnlyList<string>? Reasons = null,
    IReadOnlyList<string>? Verifiers = null,
    string SourceRevision = "",
    IReadOnlyList<string>? ChangedPaths = null,
    int MorePaths = 0,
    string? Summary = null);

/// <summary>The bounds of <c>review.read</c> (C29).</summary>
public static class ReviewLimits
{
    /// <summary>The most changed paths listed.</summary>
    public const int MaxPaths = 200;

    /// <summary>The longest summary given, in UTF-16 units.</summary>
    public const int MaxSummaryLength = 4_096;
}
