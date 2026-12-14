using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Canonical;
using Ag1.Domain.Ports;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Review;

/// <summary>
/// The calls a reviewer made in its review and what each showed it (2026-12-10), from its own session's recorded conversation: the
/// result of a call is the text the reviewer was shown, so a quote of a command's output is checked against exactly what it saw. A
/// shell call is named by its command; any other by its tool's name and its arguments.
/// </summary>
internal sealed class ReviewSeen
{
    private readonly List<(string Tool, string Command, JsonElement? Arguments, string Output)> _calls;

    private ReviewSeen(List<(string Tool, string Command, JsonElement? Arguments, string Output)> calls) => _calls = calls;

    /// <summary>How many calls with a result the reviewer made, <c>verdict</c> not counted.</summary>
    public int Count => _calls.Count;

    /// <summary>The calls of <paramref name="record"/>'s conversation that have a result, in order.</summary>
    public static async Task<ReviewSeen> LoadAsync(SessionRecord record, IBlobStore blobs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var asked = new Dictionary<string, ToolCallBlock>(StringComparer.Ordinal);
        var calls = new List<(string Tool, string Command, JsonElement? Arguments, string Output)>();
        foreach (Contracts.Events.RecordedMessage recorded in record.Messages)
        {
            switch (ModelCodec.DecodeMessage(await ReceiptStore.ReadAsync(blobs, recorded.Digest, cancellationToken).ConfigureAwait(false)))
            {
                case AssistantMessage answer:
                    foreach (ToolCallBlock call in answer.Blocks.OfType<ToolCallBlock>())
                    {
                        asked[call.Id] = call;
                    }

                    break;
                case ToolResultMessage result when asked.Remove(result.ToolCallId, out ToolCallBlock? call) && !string.Equals(call.Name, KernelTools.Verdict, StringComparison.Ordinal):
                    JsonElement? arguments = Parse(call.ArgumentsText);
                    string command = string.Equals(call.Name, "shell", StringComparison.Ordinal) && arguments is { ValueKind: JsonValueKind.Object } shell && shell.TryGetProperty("command", out JsonElement line) && line.ValueKind == JsonValueKind.String
                        ? line.GetString()!
                        : call.Name + " " + call.ArgumentsText;
                    calls.Add((call.Name, command, arguments, result.Content));
                    break;
            }
        }

        return new ReviewSeen(calls);
    }

    /// <summary>
    /// What <paramref name="command"/>, as the reviewer cites it, showed: the output of every call of this review it names, in order;
    /// none when the review ran no such call. A shell call is named by its command; another by its tool's name and arguments.
    /// </summary>
    public IReadOnlyList<string> Outputs(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        string wanted = QuoteText.Normalize(command);
        (string Tool, JsonElement? Arguments)? named = Named(command);
        return [.. _calls
            .Where(call => string.Equals(QuoteText.Normalize(call.Command), wanted, StringComparison.Ordinal)
                || (named is { } other && string.Equals(other.Tool, call.Tool, StringComparison.Ordinal) && other.Arguments is { } given && call.Arguments is { } made && SameArguments(given, made)))
            .Select(static call => call.Output)];
    }

    /// <summary>A tool's name followed by its arguments as JSON, as a cited command may name a call that is not shell's.</summary>
    private static (string Tool, JsonElement? Arguments)? Named(string command)
    {
        string trimmed = command.Trim();
        int space = trimmed.IndexOf(' ', StringComparison.Ordinal);
        return space > 0 && Parse(trimmed[(space + 1)..]) is { ValueKind: JsonValueKind.Object } arguments ? (trimmed[..space], arguments) : null;
    }

    private static bool SameArguments(JsonElement one, JsonElement other)
    {
        try
        {
            return CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(one.GetRawText())).AsSpan().SequenceEqual(CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(other.GetRawText())));
        }
        catch (CanonicalJsonException)
        {
            return false;
        }
    }

    private static JsonElement? Parse(string text)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
