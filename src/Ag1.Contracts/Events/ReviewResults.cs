namespace Ag1.Contracts.Events;

/// <summary>
/// What an independent review of a rigorous goal's work came to (journal schema 15, 2026-12-10): how many of the reviewer's findings stood
/// once their quotes were checked, how many of its checked entries verified, how many entries were dropped because their quotes never
/// verified, in how many verdict calls and model requests, and why it failed. The whole verdict, every entry with its quotes, is the
/// receipt's output artifact. A review passes only with no finding standing, at least <see cref="FewestChecked"/> checked entries verified
/// and a verdict given (<see cref="Passes"/>).
/// </summary>
/// <param name="Findings">The findings that stood.</param>
/// <param name="Checked">The checked entries that verified.</param>
/// <param name="Dropped">The entries dropped because their quotes did not verify by the last verdict call.</param>
/// <param name="VerdictCalls">The verdict calls the reviewer made, 0 when it gave none.</param>
/// <param name="Requests">The model requests the reviewer made.</param>
/// <param name="Reason">Why the review failed, in one line; absent when it passed.</param>
public sealed record ReviewResults(int Findings, int Checked, int Dropped, int VerdictCalls, int Requests, string? Reason = null)
{
    /// <summary>The fewest verified checked entries a passing review has.</summary>
    public const int FewestChecked = 5;

    /// <summary>The most findings one verdict holds.</summary>
    public const int MostFindings = 30;

    /// <summary>The most checked entries one verdict holds.</summary>
    public const int MostChecked = 40;

    /// <summary>The most verdict calls one review makes.</summary>
    public const int MostVerdictCalls = 3;

    /// <summary>The most model requests one review makes.</summary>
    public const int MostRequests = 60;

    /// <summary>The longest reason, in UTF-16 units.</summary>
    public const int MaxReason = 1_000;

    /// <summary>Whether these results are a pass: no finding standing, enough checked, a verdict given and no reason to fail.</summary>
    public bool Passes() => Findings == 0 && Checked >= FewestChecked && VerdictCalls >= 1 && Reason is null;

    /// <summary>
    /// Whether these results are well formed: counts within their limits, and a reason whenever they are not a pass; a review stopped before
    /// its verdict was final has a reason even when its counts would pass.
    /// </summary>
    public bool IsWellFormed() =>
        Findings is >= 0 and <= MostFindings
        && Checked is >= 0 and <= MostChecked
        && Dropped is >= 0 and <= MostFindings + MostChecked
        && VerdictCalls is >= 0 and <= MostVerdictCalls
        && Requests is >= 0 and <= MostRequests
        && Reason is null or { Length: >= 1 and <= MaxReason }
        && (Reason is not null || (Findings == 0 && Checked >= FewestChecked && VerdictCalls >= 1));
}
