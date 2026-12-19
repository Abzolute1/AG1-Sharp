using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>artifact</c> tool (design spec P4.4 contract 6; plan revision 38, design notes
/// S2). A Kernel tool: it reads the session's stored artifacts and changes its leases, and the Kernel runs it without
/// the tool host. <c>read</c> and <c>search</c> work on the stored bytes and render nothing (CV-8).
/// </summary>
internal sealed class ArtifactSpec : ToolSpec
{
    private const string Description =
        "Read back what is stored: every earlier tool result, call argument and command output whole, also where the conversation "
        + "shows it only in part. read returns lines (\"120-180\", or the line to start at), numbered, or length bytes from offset, "
        + "with the next part; search finds text in one artifact or all, best matches first, each with "
        + "the read call that shows it (limit default 12); list shows them, newest first; lease keeps a result whole "
        + "in view for minutes (default 120; at most 16 leases), release ends it.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["op"],
          "properties": {
            "op": { "type": "string", "enum": ["list", "read", "search", "lease", "release"] },
            "id": { "type": "string", "minLength": 1, "maxLength": 64, "description": "art_..." },
            "offset": { "type": "integer", "minimum": 0 },
            "lines": { "type": "string", "minLength": 1, "maxLength": 23 },
            "length": { "type": "integer", "minimum": 2048, "maximum": 32768 },
            "query": { "type": "string", "minLength": 1, "maxLength": 200 },
            "limit": { "type": "integer", "minimum": 1, "maximum": 50 },
            "minutes": { "type": "integer", "minimum": 1, "maximum": 1440 }
          }
        }
        """;

    public ArtifactSpec()
        : base(Describe(ToolNames.Artifact, Description, InputSchema, ToolEffect.StateOnly, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, ["op"])
            with
        { DurableState = DurableState.Session })
    {
    }

    /// <summary>
    /// A call that names an <c>id</c> and a part of it (<c>offset</c>, <c>length</c> or <c>lines</c>) but no <c>op</c> can only
    /// be a read (dev run of 2026-12-10): it is given <c>op: "read"</c>. A call with an id alone is left as it came, since a
    /// lease and a release take that shape too.
    /// </summary>
    public override JsonDocument? Normalize(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object || arguments.TryGetProperty("op", out _) || !arguments.TryGetProperty("id", out _)
            || !arguments.EnumerateObject().Any(static member => member.Name is "offset" or "length" or "lines")
            || !arguments.EnumerateObject().All(static member => member.Name is "id" or "offset" or "length" or "lines"))
        {
            return null;
        }

        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("op", "read");
            foreach (JsonProperty member in arguments.EnumerateObject())
            {
                member.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        return JsonDocument.Parse(buffer.WrittenMemory);
    }

    public override string? Check(JsonElement arguments)
    {
        string op = Text(arguments, "op")!;
        return op switch
        {
            "read" => Members.Check(arguments, op, ["id"], ["op", "id", "offset", "length", "lines"], null),
            "search" => Members.Check(arguments, op, ["query"], ["op", "query", "id", "limit"], null),
            "lease" => Members.Check(arguments, op, ["id"], ["op", "id", "minutes"], null),
            "release" => Members.Check(arguments, op, ["id"], ["op", "id"], null),
            _ => Members.Check(arguments, op, [], ["op"], null),
        };
    }

    /// <summary>A page read is shown as its text after one line that says where it is; anything else as its JSON.</summary>
    public override string Render(ToolReceipt receipt)
    {
        JsonElement data = receipt.Data;
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("text", out JsonElement text) || !data.TryGetProperty("artifact", out JsonElement artifact))
        {
            return data.GetRawText();
        }

        long offset = data.GetProperty("offset").GetInt64();
        long bytes = data.GetProperty("bytes").GetInt64();
        long total = data.GetProperty("total").GetInt64();
        var shown = new StringBuilder();
        shown.Append(CultureInfo.InvariantCulture, $"artifact {artifact.GetString()}: bytes {offset} to {offset + bytes} of {total}");
        shown.Append(data.TryGetProperty("next", out JsonElement next) && next.ValueKind == JsonValueKind.Number
            ? string.Create(CultureInfo.InvariantCulture, $"; next offset {next.GetInt64()}")
            : "; the end");
        if (data.TryGetProperty("fits", out JsonElement fits) && fits.ValueKind == JsonValueKind.Number)
        {
            shown.Append(CultureInfo.InvariantCulture, $"\nat most {fits.GetInt64()} bytes a read fit this context, not the length asked");
        }

        // A read by lines says which lines, of how many, and the lines to read next (context pass 2B).
        if (data.TryGetProperty("lines", out JsonElement lines) && data.TryGetProperty("totalLines", out JsonElement totalLines))
        {
            shown.Append(CultureInfo.InvariantCulture, $"\nlines {lines.GetString()} of {totalLines.GetInt64()}");
            if (data.TryGetProperty("partialLine", out JsonElement partial) && partial.ValueKind == JsonValueKind.True)
            {
                shown.Append(CultureInfo.InvariantCulture, $"; line continues at offset {offset + bytes}");
            }
            else
            {
                shown.Append(data.TryGetProperty("nextLines", out JsonElement nextLines) ? $"; next lines \"{nextLines.GetString()}\"" : "; the end");
            }
        }

        return shown.Append('\n').Append(text.GetString()).ToString();
    }
}
