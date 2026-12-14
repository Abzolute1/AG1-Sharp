using Ag1.Domain.GitHub;

namespace Ag1.Host.GitHub.Git;

/// <summary>
/// What a repository's server says it holds when a smart-HTTP exchange begins (gitprotocol-http, "Smart Clients"): each branch and the
/// commit it holds, the capabilities, and for <c>git-upload-pack</c> the branch <c>HEAD</c> names, which is the default branch. Tags and
/// every other ref are read past: the Host neither fetches nor pushes them.
/// </summary>
/// <param name="Heads">Each branch, without <c>refs/heads/</c>, and its commit.</param>
/// <param name="Capabilities">The capabilities of the first line.</param>
/// <param name="DefaultBranch">The branch <c>HEAD</c> names, from the <c>symref</c> capability; null when not said.</param>
/// <param name="Objects">Every object name the server advertised, tags' included: what a pack sent to it may leave out.</param>
internal sealed record GitAdvertisement(IReadOnlyDictionary<string, string> Heads, IReadOnlySet<string> Capabilities, string? DefaultBranch, IReadOnlySet<string> Objects)
{
    /// <summary>The most refs read.</summary>
    public const int MaxRefs = 50_000;

    /// <summary>Reads an advertisement from <paramref name="body"/>, the answer to <c>info/refs?service=</c><paramref name="service"/>.</summary>
    /// <exception cref="InvalidDataException">The body is not one.</exception>
    public static async Task<GitAdvertisement> ReadAsync(Stream body, string service, CancellationToken cancellationToken)
    {
        byte[]? first = await GitPackets.ReadAsync(body, cancellationToken).ConfigureAwait(false);
        if (first is null || !string.Equals(GitPackets.Text(first), "# service=" + service, StringComparison.Ordinal))
        {
            throw new InvalidDataException("GitHub's answer is not the start of a git exchange.");
        }

        // The service line is followed by a flush.
        if (await GitPackets.ReadAsync(body, cancellationToken).ConfigureAwait(false) is not { Length: 0 })
        {
            throw new InvalidDataException("GitHub's answer is not the start of a git exchange.");
        }

        var heads = new Dictionary<string, string>(StringComparer.Ordinal);
        var objects = new HashSet<string>(StringComparer.Ordinal);
        HashSet<string> capabilities = [];
        string? defaultBranch = null;
        int count = 0;
        while (await GitPackets.ReadAsync(body, cancellationToken).ConfigureAwait(false) is { Length: > 0 } line)
        {
            if (++count > MaxRefs)
            {
                throw new InvalidDataException("GitHub advertised more refs than AG1 Sharp reads.");
            }

            string text = GitPackets.Text(line);
            int nul = text.IndexOf('\0', StringComparison.Ordinal);
            if (nul >= 0)
            {
                foreach (string capability in text[(nul + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    capabilities.Add(capability);
                    if (capability.StartsWith("symref=HEAD:refs/heads/", StringComparison.Ordinal))
                    {
                        defaultBranch = capability["symref=HEAD:refs/heads/".Length..];
                    }
                }

                text = text[..nul];
            }

            string[] parts = text.Split(' ', 2);
            if (parts.Length != 2 || !GitCommits.IsId(parts[0]))
            {
                throw new InvalidDataException("GitHub advertised a ref git does not write.");
            }

            if (string.Equals(parts[0], GitCommits.Zero, StringComparison.Ordinal))
            {
                continue;
            }

            objects.Add(parts[0]);
            if (parts[1].StartsWith("refs/heads/", StringComparison.Ordinal))
            {
                heads[parts[1]["refs/heads/".Length..]] = parts[0];
            }
        }

        return new GitAdvertisement(heads, capabilities, defaultBranch, objects);
    }
}
