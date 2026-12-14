using System.Buffers;
using System.Text.Json;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Writes the catalog's cache file (<see cref="CatalogFile"/>, format 2) as a reading of the registry goes (2026-12-03), a page at a
/// time, so that a reading of tens of thousands of servers never holds them all: each record on a line of its own as the registry sent it,
/// less what is never read (the publisher's own <c>_meta</c> and the schema's address); a deleted server is not written. A reading of
/// changes is then merged with the kept file a line at a time: a server the reading listed replaces the kept one, deleted or not; the
/// others are kept as they were. The file is complete only once <see cref="Finish"/> wrote its last line; until then it is not read.
/// </summary>
internal sealed class CatalogFileWriter : IDisposable
{
    private const string Official = "io.modelcontextprotocol.registry/official";
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 32 };

    private readonly FileStream _stream;
    private readonly ArrayBufferWriter<byte> _record = new(16 * 1024);
    private readonly HashSet<string> _named = new(StringComparer.OrdinalIgnoreCase);
    private bool _first = true;

    /// <summary>A file at <paramref name="path"/>, replaced when it exists.</summary>
    public CatalogFileWriter(string path)
    {
        _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 256 * 1024);
        _stream.Write(CatalogFile.Opening);
    }

    /// <summary>How many records were written.</summary>
    public int Written { get; private set; }

    /// <summary>Writes one record of a page, unless the registry deleted it; its name is remembered either way.</summary>
    public void Add(JsonElement record)
    {
        if (record.ValueKind != JsonValueKind.Object || !record.TryGetProperty("server", out JsonElement server) || server.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (CatalogText.Member(server, "name") is { } name)
        {
            _named.Add(name);
        }

        JsonElement official = record.TryGetProperty("_meta", out JsonElement meta) && meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty(Official, out JsonElement found) ? found : default;
        if (string.Equals(CatalogText.Member(official, "status"), "deleted", StringComparison.Ordinal))
        {
            return;
        }

        _record.ResetWrittenCount();
        using (var writer = new Utf8JsonWriter(_record))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("server");
            writer.WriteStartObject();
            foreach (JsonProperty property in server.EnumerateObject())
            {
                if (property.Name is not ("_meta" or "$schema"))
                {
                    property.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
            if (official.ValueKind == JsonValueKind.Object)
            {
                writer.WritePropertyName("_meta");
                writer.WriteStartObject();
                writer.WritePropertyName(Official);
                official.WriteTo(writer);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        Line(_record.WrittenSpan);
    }

    /// <summary>Writes the records of the kept file at <paramref name="kept"/> that this reading did not list, a line at a time.</summary>
    /// <exception cref="InvalidDataException">The kept file is not one this build wrote whole.</exception>
    public void Merge(string kept)
    {
        if (CatalogFile.Meta(kept) is null)
        {
            throw new InvalidDataException("The kept catalog could not be read.");
        }

        CatalogFile.Each(kept, RegistryReader.MaxRecordChars * 4, (_, record) =>
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(record, Options);
                string? name = document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("server", out JsonElement server) ? CatalogText.Member(server, "name") : null;
                if (name is not null && !_named.Contains(name))
                {
                    Line(record.Span);
                }
            }
            catch (JsonException)
            {
                // A line that is not a record is not kept.
            }
        });
    }

    /// <summary>Ends the file with its format, where and when it was read and the registry's <c>ETag</c>.</summary>
    public void Finish(string source, DateTimeOffset fetchedAt, string? etag)
    {
        _stream.Write(CatalogFile.Closing(source, fetchedAt, etag));
        _stream.Flush(flushToDisk: true);
    }

    public void Dispose() => _stream.Dispose();

    private void Line(ReadOnlySpan<byte> record)
    {
        if (!_first)
        {
            _stream.Write("\n,"u8);
        }

        _stream.Write(record);
        _first = false;
        Written++;
    }
}
