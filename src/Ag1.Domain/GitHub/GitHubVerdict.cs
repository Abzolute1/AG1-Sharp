namespace Ag1.Domain.GitHub;

/// <summary>The GitHub decision's answer: run, ask with the sentence the approval shows, or refuse with the sentence the model and the user read.</summary>
/// <param name="Outcome">Run, ask or refuse.</param>
/// <param name="Sentence">Why it asks, or why it is refused and where to change it; for a run, what it is.</param>
/// <param name="Facts">What the table said, for the policy; null when refused.</param>
public sealed record GitHubVerdict(GitHubOutcome Outcome, string Sentence, GitHubFacts? Facts);
