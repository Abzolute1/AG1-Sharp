namespace Ag1.Host.GitHub;

/// <summary>What GitHub answered one request the Host sent (2026-12-03).</summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Headers">GitHub's headers.</param>
/// <param name="Body">The body, at most <see cref="Domain.GitHub.GitHubResponse.MaxBytes"/>.</param>
/// <param name="Truncated">Whether the body was cut.</param>
internal sealed record GitHubAnswer(int Status, IReadOnlyList<KeyValuePair<string, string>> Headers, byte[] Body, bool Truncated)
{
    /// <summary>For a refusal, what it means and what to do, in plain words; null when GitHub's message says it.</summary>
    public string? Problem { get; init; }

    /// <summary>Whether GitHub said the page had not changed (304) and this is what was kept from before.</summary>
    public bool FromKept { get; init; }

    /// <summary>Whether the status is a success.</summary>
    public bool Succeeded => Status is >= 200 and < 300;

    /// <summary>GitHub's own message in a JSON body, or null.</summary>
    public string? Message => GitHubClient.MessageOf(Body);

    /// <summary>One of GitHub's headers, or null.</summary>
    public string? Header(string name) =>
        Headers.Where(header => string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase)).Select(static header => header.Value).FirstOrDefault();
}
