using System.Security.Cryptography;
using System.Text;

namespace Ag1.Host.GitHub.Git;

/// <summary>
/// The pack inside a bundle the container's git made for a push (GitHub stage 2). The bundle comes from the container, so it is read as
/// untrusted: a v2 or v3 header of at most 64 KiB, made of prerequisite and ref lines and, in v3, only the SHA-1 object format; then a pack
/// whose header says <c>PACK</c> version 2 or 3 and whose last 20 bytes are the SHA-1 of the rest. Anything else is not a bundle, and
/// nothing is sent.
/// </summary>
internal static class GitBundle
{
    /// <summary>The most bytes the header may take.</summary>
    public const int MaxHeader = 64 * 1024;

    /// <summary>The pack of <paramref name="bundle"/>; empty for an empty bundle (nothing new to send).</summary>
    /// <exception cref="InvalidDataException">It is not a bundle with a whole pack.</exception>
    public static ReadOnlyMemory<byte> PackOf(ReadOnlyMemory<byte> bundle)
    {
        if (bundle.Length == 0)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        ReadOnlySpan<byte> bytes = bundle.Span;
        int at = 0;
        string first = Line(bytes, ref at);
        bool v3 = string.Equals(first, "# v3 git bundle", StringComparison.Ordinal);
        if (!v3 && !string.Equals(first, "# v2 git bundle", StringComparison.Ordinal))
        {
            throw new InvalidDataException("It does not begin as a git bundle.");
        }

        while (true)
        {
            string line = Line(bytes, ref at);
            if (line.Length == 0)
            {
                break;
            }

            bool fits = line[0] switch
            {
                '@' => v3 && string.Equals(line, "@object-format=sha1", StringComparison.Ordinal),
                '-' => line.Length >= 41 && IsHex(line.AsSpan(1, 40)) && (line.Length == 41 || line[41] == ' '),
                _ => line.Length > 41 && IsHex(line.AsSpan(0, 40)) && line[40] == ' ',
            };
            if (!fits)
            {
                throw new InvalidDataException("Its header has a line a git bundle does not have.");
            }
        }

        ReadOnlySpan<byte> pack = bytes[at..];
        if (pack.Length < 32 || !pack.StartsWith("PACK"u8) || pack[4] != 0 || pack[5] != 0 || pack[6] != 0 || pack[7] is not (2 or 3))
        {
            throw new InvalidDataException("What follows its header is not a pack.");
        }

        Span<byte> sum = stackalloc byte[20];
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1))
        {
            hash.AppendData(pack[..^20]);
            hash.GetHashAndReset(sum);
        }

        if (!sum.SequenceEqual(pack[^20..]))
        {
            throw new InvalidDataException("Its pack is not whole: the pack's own checksum does not match.");
        }

        return bundle[at..];
    }

    private static string Line(ReadOnlySpan<byte> bytes, ref int at)
    {
        int end = bytes[at..].IndexOf((byte)'\n');
        if (end < 0 || at + end > MaxHeader)
        {
            throw new InvalidDataException("Its header does not end where a git bundle's does.");
        }

        string line = Encoding.UTF8.GetString(bytes.Slice(at, end));
        at += end + 1;
        return line;
    }

    private static bool IsHex(ReadOnlySpan<char> text)
    {
        foreach (char c in text)
        {
            if (!char.IsAsciiHexDigitLower(c))
            {
                return false;
            }
        }

        return true;
    }
}
