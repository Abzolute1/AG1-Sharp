namespace Ag1.Domain.GitHub;

/// <summary>The branch names pushed and fetched (GitHub stage 2), one rule for the Host and the container's tool: what git allows a branch to be called, without the forms that mean something else.</summary>
public static class GitBranchName
{
    /// <summary>Whether <paramref name="name"/> is a branch name git accepts under <c>refs/heads/</c>, and no other ref's.</summary>
    public static bool IsValid([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? name) =>
        name is { Length: > 0 and <= 255 } && name is not ("HEAD" or "@") && !name.StartsWith("refs/", StringComparison.Ordinal) && !name.StartsWith('-')
        && !name.StartsWith('/') && !name.EndsWith('/') && !name.EndsWith('.') && !name.EndsWith(".lock", StringComparison.Ordinal)
        && !name.Contains("..", StringComparison.Ordinal) && !name.Contains("@{", StringComparison.Ordinal) && !name.Contains("//", StringComparison.Ordinal)
        && !name.Split('/').Any(static part => part.StartsWith('.'))
        && !name.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '~' or '^' or ':' or '?' or '*' or '[' or '\\');
}
