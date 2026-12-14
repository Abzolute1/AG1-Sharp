using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Ag1.Domain.GitHub;

/// <summary>
/// Commits read from their objects' bytes (GitHub stage 2): a commit's bytes are taken only when they hash to its name, the way git names
/// objects, so nothing the workspace's git says about a commit's parents can be other than what the commit holds. From such commits the
/// Host shows what a push sends and proves that a push only adds commits on top of what the branch holds on GitHub.
/// </summary>
public static class GitCommits
{
    /// <summary>The name of no object: what a ref that does not exist holds.</summary>
    public const string Zero = "0000000000000000000000000000000000000000";

    /// <summary>The most commits a push's proof reads.</summary>
    public const int MaxRead = 500;

    /// <summary>Whether <paramref name="id"/> is an object's full name: 40 lower-case hex digits.</summary>
    public static bool IsId(string? id) => id is { Length: 40 } && id.All(static c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    /// <summary>The name git gives an object of <paramref name="kind"/> with <paramref name="content"/>: the SHA-1 of its header and its bytes.</summary>
    public static string NameOf(string kind, ReadOnlySpan<byte> content)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes(kind + " " + content.Length.ToString(CultureInfo.InvariantCulture) + "\0"));
        hash.AppendData(content);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>The commit <paramref name="id"/> read from <paramref name="raw"/>; null when the bytes do not hash to the name or are no commit.</summary>
    public static GitCommit? Read(string id, ReadOnlySpan<byte> raw)
    {
        if (!IsId(id) || !string.Equals(NameOf("commit", raw), id, StringComparison.Ordinal))
        {
            return null;
        }

        string text = Encoding.UTF8.GetString(raw);
        int end = text.IndexOf("\n\n", StringComparison.Ordinal);
        string head = end < 0 ? text : text[..end];
        string message = end < 0 ? string.Empty : text[(end + 2)..];
        var parents = new List<string>();
        string author = string.Empty;
        bool tree = false;
        foreach (string line in head.Split('\n'))
        {
            if (line.StartsWith("tree ", StringComparison.Ordinal))
            {
                tree = true;
            }
            else if (line.StartsWith("parent ", StringComparison.Ordinal) && IsId(line[7..]))
            {
                parents.Add(line[7..]);
            }
            else if (line.StartsWith("author ", StringComparison.Ordinal))
            {
                int mail = line.LastIndexOf('>');
                author = mail > 7 ? line[7..(mail + 1)] : line[7..];
            }
        }

        string subject = message.Split('\n', 2)[0].Trim();
        return tree ? new GitCommit(id, parents, new string([.. subject.Where(static c => !char.IsControl(c)).Take(200)]), author) : null;
    }

    /// <summary>
    /// Whether <paramref name="newId"/> descends from <paramref name="oldId"/> through <paramref name="commits"/>: proven when a walk from
    /// the new commit through the commits read reaches the old one. Otherwise the walk's edge: the parents it reached that are neither read
    /// nor the old commit, which only GitHub can place (at most <paramref name="most"/>).
    /// </summary>
    public static (bool Proven, IReadOnlyList<string> Edge) Descends(string newId, string oldId, IReadOnlyDictionary<string, GitCommit> commits, int most = 8)
    {
        ArgumentNullException.ThrowIfNull(commits);
        if (string.Equals(newId, oldId, StringComparison.Ordinal))
        {
            return (true, []);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal) { newId };
        var waiting = new Queue<string>([newId]);
        var edge = new List<string>();
        while (waiting.TryDequeue(out string? at))
        {
            if (!commits.TryGetValue(at, out GitCommit? commit))
            {
                if (edge.Count < most)
                {
                    edge.Add(at);
                }

                continue;
            }

            foreach (string parent in commit.Parents)
            {
                if (string.Equals(parent, oldId, StringComparison.Ordinal))
                {
                    return (true, []);
                }

                if (seen.Add(parent))
                {
                    waiting.Enqueue(parent);
                }
            }
        }

        return (false, edge);
    }
}
