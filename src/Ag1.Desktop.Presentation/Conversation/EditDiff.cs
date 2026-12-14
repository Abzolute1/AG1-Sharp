using System.Text.Json;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The lines of a file's change, as far as the Host's words show them (v11 stage B). <c>conversation.read</c> gives each file's
/// counts from its receipts, not its diff; what a diff block can show is what the model's own successful calls asked for: an
/// edit's old text removed and its new text added, and a new file's content. Arguments the Host cut, a write over an existing
/// file and any call that did not succeed show no lines: the block then says only the file and its counts.
/// </summary>
internal static class EditDiff
{
    /// <summary>The diff lines of <paramref name="change"/>, from the calls of its turn that made it.</summary>
    public static IReadOnlyList<DiffLine> Of(ChangeRow change, IEnumerable<ToolCallItem> calls)
    {
        var lines = new List<DiffLine>();
        foreach (ToolCallItem call in calls.Where(call => string.Equals(call.Outcome, CallOutcomes.Done, StringComparison.Ordinal) && string.Equals(call.Summary, change.Path, StringComparison.Ordinal)))
        {
            List<DiffLine> made = Made(call, created: string.Equals(change.Kind, ChangeKinds.Created, StringComparison.Ordinal));
            if (made.Count == 0)
            {
                continue;
            }

            if (lines.Count > 0)
            {
                lines.Add(new DiffLine(DiffLineKind.Gap, string.Empty));
            }

            lines.AddRange(made);
        }

        return lines;
    }

    /// <summary>The lines one call asked for (the work list's row): an edit's old and new text, a write's content as added lines.</summary>
    public static IReadOnlyList<DiffLine> OfCall(ToolCallItem call) => Made(call, created: true);

    private static List<DiffLine> Made(ToolCallItem call, bool created)
    {
        var lines = new List<DiffLine>();
        try
        {
            using var arguments = JsonDocument.Parse(call.Arguments);
            JsonElement root = arguments.RootElement;
            if (string.Equals(call.Tool, "edit", StringComparison.Ordinal) && root.TryGetProperty("edits", out JsonElement edits) && edits.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement edit in edits.EnumerateArray())
                {
                    if (lines.Count > 0)
                    {
                        lines.Add(new DiffLine(DiffLineKind.Gap, string.Empty));
                    }

                    lines.AddRange(LineDiff.Of(Split(Text(edit, "oldText")), Split(Text(edit, "newText"))));
                }
            }
            else if (created && string.Equals(call.Tool, "write", StringComparison.Ordinal))
            {
                Add(lines, DiffLineKind.Added, Text(root, "content"));
            }
        }
        catch (JsonException)
        {
            // Arguments the Host cut are not whole JSON: the block shows the counts alone.
            lines.Clear();
        }

        return lines;
    }

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static void Add(List<DiffLine> lines, DiffLineKind kind, string text) => lines.AddRange(Split(text).Select(line => new DiffLine(kind, line)));

    /// <summary>The lines of <paramref name="text"/>, without the empty one after a last line break; none for no text.</summary>
    private static string[] Split(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }

        string[] split = text.ReplaceLineEndings("\n").Split('\n');
        return split.Length > 1 && split[^1].Length == 0 ? split[..^1] : split;
    }
}
