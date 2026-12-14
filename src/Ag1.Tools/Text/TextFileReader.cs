using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Primitives;
using Ag1.Tools.Data;

namespace Ag1.Tools.Text;

/// <summary>
/// What <c>read</c> makes of a file (design spec P3.4 contract 8), in one pass over a file of any size: a range of numbered lines
/// within a byte budget and the digest of the whole file. The file is decoded in the encoding its byte order mark declares, UTF-8
/// without one, and the result names it (audit T7). The tool host's <c>read</c> and the Host's attached files (2026-12-03) both read
/// through here, so an attached file is exactly what <c>read</c> would have returned.
/// </summary>
public static class TextFileReader
{
    /// <summary>Room for the lines above the text: path, digest, encoding and range.</summary>
    public const int HeaderReserveBytes = 1_024;

    private const int BufferBytes = 64 * 1024;

    /// <summary>
    /// Reads <paramref name="file"/>, named <paramref name="path"/> in the result: lines from <paramref name="offset"/> (from 1), at most
    /// <paramref name="limit"/>, within <paramref name="budgetBytes"/> of result. The data is null for a file that is not text (it holds
    /// NUL characters); its digest and size are given either way.
    /// </summary>
    public static async Task<(ReadData? Data, string Sha256, long Bytes)> ReadAsync(Stream file, string path, int offset, int limit, int budgetBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var window = new LineWindow(Math.Max(offset, 1), Math.Clamp(limit, 1, ToolLimits.ReadLines), budgetBytes - HeaderReserveBytes);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long total = 0;
        byte[] buffer = new byte[BufferBytes];
        Feed? feed = null;
        bool binary = false;
        int read;
        while ((read = await file.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            binary |= total == 0 && TextFile.LooksBinary(buffer.AsSpan(0, read));
            hash.AppendData(buffer, 0, read);
            if (!binary)
            {
                feed ??= new Feed(TextEncoding.Detect(buffer.AsSpan(0, read)), window);
                feed.Add(buffer.AsSpan(0, read), first: total == 0);
            }

            total += read;
        }

        string digest = ExpectedDigest.Hex(new Sha256Digest(hash.GetHashAndReset()));
        if (binary)
        {
            return (null, digest, total);
        }

        feed?.Complete();
        LineWindowResult lines = window.Complete();
        return (new ReadData(path, digest, total, lines.FirstLine, lines.LineCount, lines.TotalLines, lines.Truncated, lines.NextOffset, lines.Text, feed?.EncodingName ?? TextEncoding.Utf8.Name), digest, total);
    }

    /// <summary>
    /// Gives the window the file as UTF-8, whose line feeds it splits at: UTF-8 as it is, checked on the way; UTF-16
    /// transcoded, its byte order mark left out.
    /// </summary>
    private sealed class Feed(TextEncoding encoding, LineWindow window)
    {
        private readonly Decoder? _utf16 = encoding.IsUtf16 ? encoding.Display.GetDecoder() : null;
        private readonly Decoder _check = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetDecoder();
        private readonly char[] _scratch = new char[BufferBytes + 4];
        private bool _invalid;

        /// <summary>The encoding as the result names it.</summary>
        public string EncodingName => _invalid ? ReadData.NotUtf8 : encoding.Name;

        public void Add(ReadOnlySpan<byte> chunk, bool first)
        {
            if (_utf16 is null)
            {
                Check(chunk, flush: false);
                window.Add(chunk);
                return;
            }

            ReadOnlySpan<byte> body = first ? chunk[encoding.Preamble.Count..] : chunk;
            Transcode(body, flush: false);
        }

        public void Complete()
        {
            if (_utf16 is null)
            {
                Check([], flush: true);
            }
            else
            {
                Transcode([], flush: true);
            }
        }

        private void Check(ReadOnlySpan<byte> chunk, bool flush)
        {
            if (_invalid)
            {
                return;
            }

            try
            {
                // Decoded, not only counted, so a character split between two chunks is carried over.
                _ = _check.GetChars(chunk, _scratch, flush);
            }
            catch (DecoderFallbackException)
            {
                _invalid = true;
            }
        }

        private void Transcode(ReadOnlySpan<byte> bytes, bool flush)
        {
            char[] chars = new char[_utf16!.GetCharCount(bytes, flush)];
            int count = _utf16.GetChars(bytes, chars, flush);
            window.Add(Encoding.UTF8.GetBytes(chars, 0, count));
        }
    }
}
