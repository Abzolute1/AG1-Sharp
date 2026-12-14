namespace Ag1.Domain.GitHub;

/// <summary>What a fetch brought (GitHub stage 2).</summary>
/// <param name="Heads">Each branch fetched, without <c>refs/heads/</c>, and the commit it holds on GitHub.</param>
/// <param name="DefaultBranch">The repository's default branch, as GitHub named it; null when GitHub did not say.</param>
/// <param name="Pack">The pack's file name in the write container's scratch folder; null when nothing new came.</param>
/// <param name="Bytes">The pack's size.</param>
public sealed record GitHubFetched(IReadOnlyDictionary<string, string> Heads, string? DefaultBranch, string? Pack, long Bytes);
