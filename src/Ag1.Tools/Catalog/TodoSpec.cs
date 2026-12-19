using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>todo</c> tool (design spec P4.4 contract 2, row T-28; plan revision 36,
/// design notes). A Kernel tool: it changes the session's todo list in the journal and
/// nothing else, and the Kernel runs it without the tool host. A call adds or updates one item, or several through
/// <c>items</c> (D-P8-65); an item added with a status takes it.
/// </summary>
internal sealed class TodoSpec : ToolSpec
{
    private const string Description =
        "For work of several steps; skip it for a question or a one-step task. The steps of the work in hand, shown in <todo> at every "
        + "request: add them, keep one in_progress, mark each done. "
        + "op add (text, status) or update (id, then status or text); match_text, an item's exact title, may stand for id or agree with it. "
        + "Either add or update takes items to do several at once; op list. Done and cancelled items stay so.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["op"],
          "properties": {
            "op": { "type": "string", "enum": ["add", "update", "list"] },
            "id": { "type": "string", "minLength": 1, "maxLength": 64 },
            "match_text": { "type": "string", "minLength": 1, "maxLength": 400 },
            "text": { "type": "string", "minLength": 1, "maxLength": 400 },
            "status": { "type": "string", "enum": ["open", "in_progress", "done", "cancelled"] },
            "position": { "type": "integer", "minimum": 0, "maximum": 10000 },
            "items": {
              "type": "array",
              "maxItems": 50,
              "items": {
                "type": "object",
                "additionalProperties": false,
                "properties": {
                  "id": { "type": "string" },
                  "match_text": { "type": "string", "minLength": 1, "maxLength": 400 },
                  "text": { "type": "string" },
                  "status": { "type": "string", "enum": ["open", "in_progress", "done", "cancelled"] }
                }
              }
            }
          }
        }
        """;

    /// <summary>
    /// The words models write for a status, each with the status it means (2026-12-10: in 5 of 6 runs with a local Qwen the first
    /// call added items with "pending"). Compared without case and around spaces; a status's own word is in it too.
    /// </summary>
    private static readonly FrozenDictionary<string, string> Synonyms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["open"] = "open",
        ["pending"] = "open",
        ["todo"] = "open",
        ["not_started"] = "open",
        ["in_progress"] = "in_progress",
        ["in-progress"] = "in_progress",
        ["in progress"] = "in_progress",
        ["doing"] = "in_progress",
        ["active"] = "in_progress",
        ["done"] = "done",
        ["completed"] = "done",
        ["complete"] = "done",
        ["finished"] = "done",
        ["cancelled"] = "cancelled",
        ["canceled"] = "cancelled",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public TodoSpec()
        : base(Describe(ToolNames.Todo, Description, InputSchema, ToolEffect.StateOnly, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, ["op"])
            with
        { DurableState = DurableState.Session })
    {
    }

    /// <summary>
    /// What each op needs: an add, the text of its item; an update, an id or exact title; an item of items, either of those, since each
    /// item of items is taken by its own shape (an id or title changes, text alone adds). An agreeing id/title pair is
    /// accepted, while a conflicting or duplicated target fails closed in the Kernel. A member add or update does not use is
    /// ignored rather than refused; list, which returns the whole list, takes no other member. Every refusal says what to send.
    /// </summary>
    public override string? Check(JsonElement arguments)
    {
        string op = Text(arguments, "op")!;
        if (op is not ("add" or "update"))
        {
            // list returns the whole list and takes nothing else: a member given with it would only seem to filter or change it.
            return arguments.EnumerateObject().Select(static member => member.Name).FirstOrDefault(static name => name is not "op") is { } extra
                ? $"$/{extra}: op list takes no other argument; it returns the whole list"
                : null;
        }

        string needed = op is "add" ? "text" : "id";
        bool many = arguments.TryGetProperty("items", out JsonElement items);
        bool hasId = arguments.TryGetProperty("id", out _);
        bool hasMatch = arguments.TryGetProperty("match_text", out _);
        if (!many && !arguments.TryGetProperty(needed, out _) && !(op is "update" && hasMatch))
        {
            return op is "add"
                ? "$/text: op add needs the item's text, or items: [{\"text\": ...}, ...] for several"
                : "$/id: op update needs the item's id or exact match_text, or items: [{\"id\" or \"match_text\": ..., \"status\": ...}, ...] for several";
        }

        if (op is "add" && arguments.TryGetProperty("id", out _))
        {
            return "$/id: op add makes a new item and its id; to change an item, send op update with its id";
        }

        if (op is "add" && hasMatch)
        {
            return "$/match_text: only op update uses match_text, to select one exact unique title";
        }

        if (op is "update" && many && hasMatch)
        {
            return "$/match_text: put an exact unique title selector on one item; items may use id or match_text per item";
        }

        if (many)
        {
            int index = 0;
            // Each item is taken by its own shape, under add and update alike (2026-12-10): an id or exact match_text changes that
            // item, and text with neither adds a new one; the Kernel applies them in the order given, all or nothing.
            foreach (JsonElement item in items.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out _) && !item.TryGetProperty("match_text", out _) && !item.TryGetProperty("text", out _))
                {
                    return string.Create(CultureInfo.InvariantCulture, $"$/items/{index}: each item needs id or exact match_text to change an item, or text to add a new one");
                }

                index++;
            }
        }

        return null;
    }

    /// <summary>The call with each status, its own and its items', in the schema's word when it is a word models write for one.</summary>
    public override JsonDocument? Normalize(JsonElement arguments)
    {
        bool items = arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("items", out JsonElement listed)
            && listed.ValueKind == JsonValueKind.Array && listed.EnumerateArray().Any(Renamed);
        if (!Renamed(arguments) && !items)
        {
            return null;
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteItem(writer, arguments, nested: true);
        }

        return JsonDocument.Parse(buffer.WrittenMemory);
    }

    public override string Render(ToolReceipt receipt) => receipt.Data.GetRawText();

    /// <summary>The schema's word for the status <paramref name="given"/>; null when it names none.</summary>
    private static string? Status(string given) => Synonyms.TryGetValue(given.Trim(), out string? word) ? word : null;

    /// <summary>Whether <paramref name="item"/> has a status written in another word than the schema's.</summary>
    private static bool Renamed(JsonElement item) =>
        item.ValueKind == JsonValueKind.Object && Text(item, "status") is { } given && Status(given) is { } word && !string.Equals(word, given, StringComparison.Ordinal);

    /// <summary>Writes <paramref name="item"/> with its status in the schema's word and, when <paramref name="nested"/>, each of its items so.</summary>
    private static void WriteItem(Utf8JsonWriter writer, JsonElement item, bool nested)
    {
        writer.WriteStartObject();
        foreach (JsonProperty member in item.EnumerateObject())
        {
            if (string.Equals(member.Name, "status", StringComparison.Ordinal) && member.Value.ValueKind == JsonValueKind.String && Status(member.Value.GetString()!) is { } word)
            {
                writer.WriteString(member.Name, word);
            }
            else if (nested && string.Equals(member.Name, "items", StringComparison.Ordinal) && member.Value.ValueKind == JsonValueKind.Array)
            {
                writer.WriteStartArray(member.Name);
                foreach (JsonElement one in member.Value.EnumerateArray())
                {
                    if (one.ValueKind == JsonValueKind.Object)
                    {
                        WriteItem(writer, one, nested: false);
                    }
                    else
                    {
                        one.WriteTo(writer);
                    }
                }

                writer.WriteEndArray();
            }
            else
            {
                member.WriteTo(writer);
            }
        }

        writer.WriteEndObject();
    }
}
