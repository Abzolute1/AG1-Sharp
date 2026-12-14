namespace Ag1.Host.GitHub;

/// <summary>One of the owner's repositories.</summary>
/// <param name="FullName"><c>owner/name</c>.</param>
/// <param name="Private">Whether it is private.</param>
/// <param name="Description">Its description, plain text; null for none.</param>
/// <param name="Permission">What GitHub lets the owner do: <c>admin</c>, <c>write</c> or <c>read</c>.</param>
internal sealed record GitHubRepository(string FullName, bool Private, string? Description, string Permission);
