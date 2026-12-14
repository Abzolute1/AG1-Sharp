using System.Text.Json;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// What a row of the work list opens to (the owner's step list of 2026-12-03): an edit's or a write's diff, a command as it was given,
/// a search's pattern and where it looked, a web call's pages, an agent's task; for anything else, the arguments the model sent. The
/// reason a call did not finish comes with each, in words. <c>conversation.read</c> carries no call's output: a command's output, a
/// search's hits and a read's lines are read when the row is opened (<see cref="WorkResults"/>).
/// </summary>
internal static class WorkDetails
{
    /// <summary>The detail of <paramref name="call"/>: its kind, its code, its words, its diff lines.</summary>
    public static (WorkDetailKind Kind, string Code, string Note, IReadOnlyList<DiffLine> Lines) Of(ToolCallItem call)
    {
        string note = call.HasNote ? call.NoteLine : string.Empty;
        switch (call.Tool)
        {
            case "edit" or "write" when string.Equals(call.Outcome, Ag1.Contracts.Ipc.CallOutcomes.Done, StringComparison.Ordinal):
                IReadOnlyList<DiffLine> lines = EditDiff.OfCall(call);
                return lines.Count > 0
                    ? (WorkDetailKind.Diff, string.Empty, note, lines)
                    : (WorkDetailKind.Words, string.Empty, Joined(note, "The change is too long to show here; the Changes panel has the file."), []);
            case "shell" or "job":
                return (WorkDetailKind.Code, WorkWords.Argument(call.Arguments, "command") ?? call.Summary, Joined(note, Where(call.Arguments, "cwd")), []);
            case "grep":
                return (WorkDetailKind.Code, WorkWords.Argument(call.Arguments, "pattern") ?? call.Summary, Joined(note, Where(call.Arguments, "path")), []);
            case "find":
                return (WorkDetailKind.Code, WorkWords.Argument(call.Arguments, "glob") ?? call.Summary, Joined(note, Where(call.Arguments, "path")), []);
            case "task":
                return (WorkDetailKind.Words, string.Empty, Joined(WorkWords.Argument(call.Arguments, "prompt") ?? call.Summary, note), []);
            case "web_search" or "web_fetch" when call.SourceItems.Count > 0:
                return (WorkDetailKind.Sources, string.Empty, note, []);
            case "read" or "ls" or "source_context" or "artifact" or "web_fetch":
                return (WorkDetailKind.Code, call.Summary.Length > 0 ? call.Summary : ".", note, []);
            default:
                return (WorkDetailKind.Code, Pretty(call.Arguments), note, []);
        }
    }

    private static string Where(string arguments, string name) =>
        WorkWords.Argument(arguments, name) is { Length: > 0 } place && !string.Equals(place, ".", StringComparison.Ordinal) ? "In " + place : string.Empty;

    private static string Joined(string first, string second) => first.Length == 0 ? second : second.Length == 0 ? first : first + "\n" + second;

    /// <summary>The arguments indented for reading; as sent when they are not whole JSON.</summary>
    private static string Pretty(string arguments)
    {
        if (arguments.Length == 0)
        {
            return "(no arguments)";
        }

        try
        {
            using var document = JsonDocument.Parse(arguments);
            var buffer = new System.Buffers.ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                document.RootElement.WriteTo(writer);
            }

            return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
        }
        catch (JsonException)
        {
            return arguments;
        }
    }
}
