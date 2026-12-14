using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// What a Kernel tool's receipt says (plan revision 36, K2): the state a call leaves, in the model's words — kinds,
/// confidences and statuses in lower case, as the tools' schemas spell them.
/// </summary>
internal static class CognitionJson
{
    public static JsonElement Entry(TaskEntry entry) => Build(writer =>
    {
        writer.WritePropertyName("entry");
        WriteEntry(writer, entry);
    });

    public static JsonElement Focus(TaskFocusSet focus) => Build(writer =>
    {
        writer.WritePropertyName("focus");
        WriteFocus(writer, focus);
    });

    /// <summary>The active entries and the focus: what <c>get</c> returns.</summary>
    public static JsonElement State(CognitionRecord state) => Build(writer =>
    {
        writer.WriteStartArray("entries");
        foreach (TaskEntry entry in state.Entries.Where(static entry => entry.Status == TaskEntryStatus.Active))
        {
            WriteEntry(writer, entry);
        }

        writer.WriteEndArray();
        writer.WritePropertyName("focus");
        WriteFocus(writer, state.Focus);
    });

    public static JsonElement Item(TodoItem item) => Build(writer =>
    {
        writer.WritePropertyName("item");
        WriteItem(writer, item);
    });

    /// <summary>
    /// The result of a mutation of the session to-do list.  In addition to the item the call changed, include a compact
    /// roster of live work so a subsequent update can copy a real identifier instead of reconstructing one from an old
    /// transcript.  The identifiers remain the journal's source of identity; this is only a recovery-oriented receipt.
    /// </summary>
    public static JsonElement TodoReceipt(IEnumerable<TodoItem> touched, IEnumerable<TodoItem> roster, bool single, string? summary = null) => Build(writer =>
    {
        TodoItem[] changed = [.. touched];
        if (summary is not null)
        {
            // Only a batch taken item by item says this, so every other receipt keeps its bytes.
            writer.WriteString("done", summary);
        }

        if (single && changed.Length == 1)
        {
            writer.WritePropertyName("item");
            WriteItem(writer, changed[0]);
        }
        else
        {
            writer.WriteStartArray("items");
            foreach (TodoItem item in changed)
            {
                WriteItem(writer, item);
            }

            writer.WriteEndArray();
        }

        writer.WriteStartArray("active");
        foreach (TodoItem item in roster
            .Where(static item => item.Status is TodoStatus.Open or TodoStatus.InProgress)
            .OrderBy(static item => item.Position))
        {
            WriteItem(writer, item);
        }

        writer.WriteEndArray();
        writer.WriteString("update_selector", "Use item.id, or match_text only when its title is unique.");
    });

    /// <summary>Every item of the list, in its order: what <c>list</c> returns.</summary>
    public static JsonElement Todos(CognitionRecord state) => Items(state.Todos);

    /// <summary>The items a call added or changed, as it leaves them; or the whole list.</summary>
    public static JsonElement Items(IEnumerable<TodoItem> items) => Build(writer =>
    {
        writer.WriteStartArray("items");
        foreach (TodoItem item in items)
        {
            WriteItem(writer, item);
        }

        writer.WriteEndArray();
    });

    /// <summary>A kind, confidence or status as the model spells it: <c>InProgress</c> is <c>in_progress</c>.</summary>
    public static string Word<TEnum>(TEnum value)
        where TEnum : struct, Enum
    {
        string name = value.ToString();
        var word = new System.Text.StringBuilder(name.Length + 4);
        foreach (char c in name)
        {
            if (char.IsUpper(c) && word.Length > 0)
            {
                word.Append('_');
            }

            word.Append(char.ToLowerInvariant(c));
        }

        return word.ToString();
    }

    /// <summary>The value a model's word names, or null when it names none.</summary>
    public static TEnum? Parse<TEnum>(string? word)
        where TEnum : struct, Enum
    {
        if (word is null)
        {
            return null;
        }

        foreach (TEnum value in Enum.GetValues<TEnum>())
        {
            // The zero member is never a word: it is the value of an unset field.
            if (!EqualityComparer<TEnum>.Default.Equals(value, default) && string.Equals(Word(value), word, StringComparison.Ordinal))
            {
                return value;
            }
        }

        return null;
    }

    private static void WriteEntry(Utf8JsonWriter writer, TaskEntry entry)
    {
        writer.WriteStartObject();
        writer.WriteString("id", TypedId.Format(entry.Id));
        writer.WriteString("kind", Word(entry.Kind));
        writer.WriteString("statement", entry.Statement);
        if (entry.Confidence is { } confidence)
        {
            writer.WriteString("confidence", Word(confidence));
        }

        if (entry.Reason is { } reason)
        {
            writer.WriteString("reason", reason);
        }

        writer.WriteStartArray("sources");
        foreach (string source in entry.Sources)
        {
            writer.WriteStringValue(source);
        }

        writer.WriteEndArray();
        writer.WriteString("status", Word(entry.Status));
        if (entry.SupersededBy is { } by)
        {
            writer.WriteString("superseded_by", TypedId.Format(by));
        }

        writer.WriteEndObject();
    }

    private static void WriteFocus(Utf8JsonWriter writer, TaskFocusSet focus)
    {
        writer.WriteStartObject();
        Optional(writer, "objective", focus.Objective);
        Optional(writer, "phase", focus.Phase);
        Optional(writer, "subgoal", focus.Subgoal);
        Optional(writer, "next_action", focus.NextAction);
        Optional(writer, "blocker_id", focus.BlockerId is { } blocker ? TypedId.Format(blocker) : null);
        Optional(writer, "checkpoint_id", focus.CheckpointId is { } checkpoint ? TypedId.Format(checkpoint) : null);
        writer.WriteEndObject();
    }

    private static void WriteItem(Utf8JsonWriter writer, TodoItem item)
    {
        writer.WriteStartObject();
        writer.WriteString("id", TodoNumbers.Short(item));
        writer.WriteString("text", item.Text);
        writer.WriteString("status", Word(item.Status));
        writer.WriteNumber("position", item.Position);
        writer.WriteEndObject();
    }

    private static void Optional(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }

    public static JsonElement Build(Action<Utf8JsonWriter> members)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            members(writer);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }
}
