using Ag1.Domain.Primitives;

namespace Ag1.Domain.GitHub;

/// <summary>What the API answered one request (plan revision 114, design notes C13).</summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="ContentType">The response's <c>Content-Type</c>, or null.</param>
/// <param name="Body">The body's bytes as they came, at most <see cref="MaxBytes"/>.</param>
/// <param name="Truncated">Whether the body was longer and was cut at <see cref="MaxBytes"/>.</param>
/// <param name="Problem">
/// For a status that is not a success, what went wrong and what to do next in plain words, as the Host read it from GitHub's answer and
/// headers (2026-12-03): signed out, single sign-on, a repository the app was not given, an organisation's approval, a rate limit; null
/// when the Host has nothing to add to GitHub's own message.
/// </param>
public sealed record GitHubResponse(int Status, string? ContentType, ReadOnlyMemory<byte> Body, bool Truncated, string? Problem = null)
{
    /// <summary>The most bytes of a response kept.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;

    /// <summary>The SHA-256 of <see cref="Body"/>.</summary>
    public Sha256Digest BodySha256 => Sha256Digest.Compute(Body.Span);

    /// <summary>Whether the status is a success.</summary>
    public bool Succeeded => Status is >= 200 and < 300;
}
