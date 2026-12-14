using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// The catalog's cache file, <c>mcp-catalog/registry.json</c> (format 2, 2026-12-03): one JSON document whose records stand one to a
/// line, so that the directory can be indexed a line at a time and a record read again from where it starts, never the whole file at
/// once. The first line opens the list; each record's line is the record, after a comma for every one but the first; the last line closes
/// the list and says the format, where and when the records were read and the registry's <c>ETag</c>. A file whose last line is not that
/// (an older format, or one cut short) is not read.
/// </summary>
internal static class CatalogFile
{
    /// <summary>The format this build writes and reads.</summary>
    public const int Format = 2;

    /// <summary>The first line.</summary>
    public static readonly byte[] Opening = "{\"servers\":[\n"u8.ToArray();

    private const int Chunk = 1024 * 1024;
    private const int TailBytes = 64 * 1024;
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 32 };

    /// <summary>
    /// Calls <paramref name="record"/> with every record's line of the file at <paramref name="path"/>, without its comma and line end,
    /// and where it starts. Lines longer than <paramref name="longest"/> bytes are passed over.
    /// </summary>
    public static void Each(string path, int longest, Action<long, ReadOnlyMemory<byte>> record)
    {
        ArgumentNullException.ThrowIfNull(record);
        using FileStream stream = Open(path);
        byte[] buffer = new byte[Chunk];
        byte[] line = new byte[64 * 1024];
        int held = 0;
        long start = 0;
        long position = 0;
        bool skipping = false;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            int from = 0;
            while (from < read)
            {
                int end = Array.IndexOf(buffer, (byte)'\n', from, read - from);
                int take = (end < 0 ? read : end) - from;
                if (!skipping)
                {
                    if (held + take > longest)
                    {
                        skipping = true;
                    }
                    else
                    {
                        if (held + take > line.Length)
                        {
                            Array.Resize(ref line, Math.Max(line.Length * 2, held + take));
                        }

                        Buffer.BlockCopy(buffer, from, line, held, take);
                        held += take;
                    }
                }

                if (end < 0)
                {
                    break;
                }

                if (!skipping)
                {
                    Pass(line.AsMemory(0, held), start, record);
                }

                position += end - from + 1;
                (start, held, skipping, from) = (position, 0, false, end + 1);
            }

            position += read - from;
        }

        if (!skipping && held > 0)
        {
            Pass(line.AsMemory(0, held), start, record);
        }
    }

    /// <summary>The record that starts at <paramref name="offset"/> and is <paramref name="length"/> bytes long, as <see cref="Each"/> gave it.</summary>
    public static byte[] ReadAt(string path, long offset, int length)
    {
        using FileStream stream = Open(path);
        stream.Position = offset;
        byte[] bytes = new byte[length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Where and when the file's records were read, from its last line; null when the file is missing, cut short or of another format.</summary>
    public static CatalogFileMeta? Meta(string path)
    {
        try
        {
            using FileStream stream = Open(path);
            int take = (int)Math.Min(stream.Length, TailBytes);
            stream.Position = stream.Length - take;
            byte[] tail = new byte[take];
            stream.ReadExactly(tail);
            int last = tail.AsSpan().TrimEnd((byte)'\n').LastIndexOf((byte)'\n');
            ReadOnlySpan<byte> line = tail.AsSpan(last + 1).TrimEnd((byte)'\n');
            if (last < 0 || !line.StartsWith("],"u8))
            {
                return null;
            }

            byte[] json = [.. "{"u8, .. line[2..]];
            using JsonDocument document = JsonDocument.Parse(json, Options);
            JsonElement root = document.RootElement;
            return root.TryGetProperty("format", out JsonElement format) && format.TryGetInt32(out int number) && number == Format
                && CatalogText.Member(root, "source") is { } source
                && DateTimeOffset.TryParse(CatalogText.Member(root, "fetchedAt"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset fetchedAt)
                ? new CatalogFileMeta(source, fetchedAt, CatalogText.Member(root, "etag"), stream.Length, File.GetLastWriteTimeUtc(path))
                : null;
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The last line of a file whose records were read from <paramref name="source"/> at <paramref name="fetchedAt"/>.</summary>
    public static byte[] Closing(string source, DateTimeOffset fetchedAt, string? etag)
    {
        var text = new StringBuilder("\n],\"format\":").Append(Format.ToString(CultureInfo.InvariantCulture))
            .Append(",\"source\":").Append(Quote(source))
            .Append(",\"fetchedAt\":").Append(Quote(fetchedAt.ToString("O", CultureInfo.InvariantCulture)));
        if (etag is not null)
        {
            text.Append(",\"etag\":").Append(Quote(etag));
        }

        return Encoding.UTF8.GetBytes(text.Append("}\n").ToString());
    }

    private static string Quote(string text) => "\"" + JsonEncodedText.Encode(text).Value + "\"";

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);

    private static void Pass(ReadOnlyMemory<byte> line, long start, Action<long, ReadOnlyMemory<byte>> record)
    {
        ReadOnlySpan<byte> span = line.Span;
        int skip = span.Length > 0 && span[0] == (byte)',' ? 1 : 0;
        if (span.Length > skip && span[skip] == (byte)'{' && !span.StartsWith(Opening.AsSpan(0, Opening.Length - 1)))
        {
            record(start + skip, line[skip..]);
        }
    }
}
