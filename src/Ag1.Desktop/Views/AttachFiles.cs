using Ag1.Contracts.Model;

namespace Ag1.Desktop.Views;

/// <summary>
/// What the composer needs to know of a file before it is attached (2026-12-03): its size, and whether it is text, from its first
/// bytes (a NUL among them marks a file that is not), as the Host's reader decides it, or an image, from its signature (images of
/// 2026-12-04). Only those bytes are read, off the UI thread; a file that cannot be read is taken as neither, and the Host checks each
/// file again when the message is sent.
/// </summary>
internal static class AttachFiles
{
    private const int Sniffed = 8 * 1024;

    /// <summary>The size of each of <paramref name="paths"/>, whether it is text and whether it is an image, in order.</summary>
    public static Task<IReadOnlyList<(string Path, long Bytes, bool IsText, bool IsImage)>> ReadAsync(IEnumerable<string> paths) =>
        Task.Run<IReadOnlyList<(string, long, bool, bool)>>(() => [.. paths.Select(Facts)]);

    private static (string Path, long Bytes, bool IsText, bool IsImage) Facts(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] start = new byte[(int)Math.Min(Sniffed, file.Length)];
            file.ReadExactly(start);
            bool image = ImageSignature.Of(start) is not null;
            return (path, file.Length, !image && !Binary(start), image);
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (path, 0, false, false);
        }
    }

    /// <summary>A NUL byte marks binary; in UTF-16 behind its byte order mark, a NUL character (two NUL bytes on a character's place).</summary>
    private static bool Binary(ReadOnlySpan<byte> start)
    {
        bool utf16 = start.Length >= 2 && ((start[0] == 0xFF && start[1] == 0xFE) || (start[0] == 0xFE && start[1] == 0xFF));
        if (!utf16)
        {
            return start.Contains((byte)0);
        }

        for (int at = 2; at + 1 < start.Length; at += 2)
        {
            if (start[at] == 0 && start[at + 1] == 0)
            {
                return true;
            }
        }

        return false;
    }
}
