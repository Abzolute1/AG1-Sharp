using Ag1.Domain.GitHub;

namespace Ag1.Kernel.GitHub;

/// <summary>One read of an action that reads several things (<c>checks_view</c>, 2026-12-03): what it read, GitHub's answer, and why it could not be read.</summary>
/// <param name="What"><c>statuses</c>, <c>checks</c> or <c>runs</c>.</param>
/// <param name="Answer">GitHub's answer; null when the request was not sent.</param>
/// <param name="Unread">Why it could not be read, in plain words; null when it was.</param>
internal sealed record GitHubPart(string What, GitHubResponse? Answer, string? Unread);
