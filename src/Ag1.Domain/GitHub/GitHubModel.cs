namespace Ag1.Domain.GitHub;

/// <summary>The model a session talks to, as the GitHub access table names models.</summary>
/// <param name="Id">The profile's id, such as <c>anthropic</c> or <c>local</c>.</param>
/// <param name="Name">The model's own name, such as <c>claude-opus-5-5</c>.</param>
/// <param name="Local">Whether it runs on this PC or the owner's own network.</param>
public sealed record GitHubModel(string Id, string Name, bool Local);
