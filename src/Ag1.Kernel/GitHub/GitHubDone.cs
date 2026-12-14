using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;

namespace Ag1.Kernel.GitHub;

/// <summary>What one call of the <c>github</c> tool came to: the model's text, the status it is reported with, its failure, and GitHub's answers to keep.</summary>
/// <param name="Text">What the model reads.</param>
/// <param name="Status">The status of the answer that decided the call.</param>
/// <param name="Failure">The call's failure; null when it succeeded.</param>
/// <param name="Answers">GitHub's answers, each with the selector it is kept under.</param>
internal sealed record GitHubDone(string Text, int Status, ToolException? Failure, IReadOnlyList<(GitHubResponse Answer, string Selector)> Answers);
