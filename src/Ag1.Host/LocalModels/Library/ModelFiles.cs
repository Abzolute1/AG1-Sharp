using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Ag1.Host.LocalModels.Library;

/// <summary>
/// A model file where it lies: its identity, which survives a rename or a move (its size and a SHA-256 of its first and last mebibyte,
/// not of the whole file, so a 20 GB model is known in milliseconds), and the parts of a split model
/// (<c>name-00001-of-00003.gguf</c>).
/// </summary>
internal static partial class ModelFiles
{
    /// <summary>How much of each end of the file the identity reads.</summary>
    public const int IdentityBytes = 1 << 20;

    /// <summary>The identity of the file at <paramref name="path"/>: 16 lower-case hexadecimal digits.</summary>
    /// <exception cref="IOException">It could not be read.</exception>
    public static string Identity(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.RandomAccess);
        return Identity(stream, stream.Length);
    }

    /// <summary>The identity of a file of <paramref name="length"/> bytes that <paramref name="stream"/> reads.</summary>
    public static string Identity(Stream stream, long length)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> size = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(size, length);
        hash.AppendData(size);
        byte[] buffer = new byte[IdentityBytes];
        hash.AppendData(buffer.AsSpan(0, ReadAt(stream, 0, buffer, (int)Math.Min(IdentityBytes, length))));
        if (length > IdentityBytes)
        {
            long tail = Math.Max(IdentityBytes, length - IdentityBytes);
            hash.AppendData(buffer.AsSpan(0, ReadAt(stream, tail, buffer, (int)(length - tail))));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset().AsSpan(0, 8));
    }

    /// <summary>
    /// The paths of every part of the model whose file is <paramref name="path"/>, first part first; just the file for a model in one
    /// file. A split model is named by its first part, and every part must be beside it.
    /// </summary>
    /// <exception cref="FileNotFoundException">A part is missing.</exception>
    public static IReadOnlyList<string> Parts(string path)
    {
        if (Split(path) is not { } split)
        {
            return [path];
        }

        string directory = Path.GetDirectoryName(path) ?? string.Empty;
        var parts = new List<string>(split.Count);
        for (int index = 1; index <= split.Count; index++)
        {
            string part = Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"{split.Stem}-{index:D5}-of-{split.Count:D5}.gguf"));
            parts.Add(File.Exists(part) ? part : throw new FileNotFoundException($"Part {index} of {split.Count} of this model is not beside it: {Path.GetFileName(part)}.", part));
        }

        return parts;
    }

    /// <summary>Whether <paramref name="path"/> is a part of a split model other than its first, which the library lists through the first.</summary>
    public static bool IsLaterPart(string path) => Split(path) is { Index: > 1 };

    /// <summary>The stem, part number and part count of a split model's file name; null for a file that is not a part.</summary>
    public static (string Stem, int Index, int Count)? Split(string path)
    {
        Match match = SplitName().Match(Path.GetFileName(path));
        if (!match.Success)
        {
            return null;
        }

        int index = int.Parse(match.Groups["index"].Value, CultureInfo.InvariantCulture);
        int count = int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture);
        return index >= 1 && index <= count && count <= 512 ? (match.Groups["stem"].Value, index, count) : null;
    }

    private static int ReadAt(Stream stream, long offset, byte[] buffer, int count)
    {
        stream.Position = offset;
        int done = 0;
        while (done < count)
        {
            int read = stream.Read(buffer, done, count - done);
            if (read <= 0)
            {
                break;
            }

            done += read;
        }

        return done;
    }

    [GeneratedRegex(@"^(?<stem>.+)-(?<index>\d{5})-of-(?<count>\d{5})\.gguf$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex SplitName();
}
