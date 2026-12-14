namespace Ag1.LiveSmoke;

/// <summary>A scenario's verdict, why, and the evidence it rests on, as the summary and the transcript show it.</summary>
/// <param name="Id">The scenario's letter.</param>
/// <param name="Title">What it checks.</param>
/// <param name="Verdict">How it came out.</param>
/// <param name="Reasons">Why, when it is not a pass; empty otherwise.</param>
/// <param name="Evidence">The fields it read and what they held.</param>
internal sealed record ScenarioResult(string Id, string Title, Verdict Verdict, IReadOnlyList<string> Reasons, IReadOnlyList<string> Evidence)
{
    /// <summary>A scenario that did not run, and why.</summary>
    public static ScenarioResult NotRun(string id, string title, string why) => new(id, title, Verdict.NotRun, [why], []);

    /// <summary>The verdict of <paramref name="fails"/> and <paramref name="unseen"/>: a fail if any check failed, else not observable if anything was unseen, else a pass.</summary>
    public static ScenarioResult Of(string id, string title, IReadOnlyList<string> fails, IReadOnlyList<string> unseen, IReadOnlyList<string> evidence)
    {
        ArgumentNullException.ThrowIfNull(fails);
        ArgumentNullException.ThrowIfNull(unseen);
        Verdict verdict = fails.Count > 0 ? Verdict.Fail : unseen.Count > 0 ? Verdict.NotObservable : Verdict.Pass;
        return new ScenarioResult(id, title, verdict, [.. fails, .. unseen], evidence);
    }
}
