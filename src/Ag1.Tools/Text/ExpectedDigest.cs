using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Primitives;

namespace Ag1.Tools.Text;

/// <summary>
/// The digest form the file tools speak with the model: 64 lowercase hex digits, or the word <c>absent</c> for
/// a file that does not exist (design spec P3.4 contract 8).
/// </summary>
public static class ExpectedDigest
{
    /// <summary>The word for a file that does not exist.</summary>
    public const string Absent = "absent";

    private const string Scheme = "sha256:";

    /// <summary>Reads the form; <paramref name="digest"/> is null for <c>absent</c>.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out Sha256Digest? digest)
    {
        digest = null;
        if (string.Equals(text, Absent, StringComparison.Ordinal))
        {
            return true;
        }

        if (text is { Length: 64 } && Sha256Digest.TryParse(Scheme + text, out Sha256Digest parsed))
        {
            digest = parsed;
            return true;
        }

        return false;
    }

    /// <summary>The form of <paramref name="digest"/>; <c>absent</c> for null.</summary>
    public static string Format(Sha256Digest? digest) => digest is { } present ? Hex(present) : Absent;

    /// <summary>The 64 hex digits of <paramref name="digest"/>.</summary>
    public static string Hex(Sha256Digest digest) => digest.ToString()[Scheme.Length..];
}
