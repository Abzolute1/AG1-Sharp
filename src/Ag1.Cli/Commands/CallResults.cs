using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Cli.Hosting;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// What a tool call gave, for <c>ag1s session read --results</c> and <c>--result</c> (2026-12-10), read through <c>conversation.result</c>:
/// the tool's own recorded data, a JSON object, shown member by member, each text whole on its own lines. A shown result is bounded to its
/// first and last characters, and the line that joins them says how much was cut and how to print all of it.
/// </summary>
internal static class CallResults
{
    /// <summary>The characters of a bounded result shown from its start.</summary>
    public const int Head = 1_500;

    /// <summary>The characters of a bounded result shown from its end.</summary>
    public const int Tail = 1_500;

    /// <summary>The most characters of one result read; a longer one is shown as the raw text of its start and end.</summary>
    public const int MostRead = 1_048_576;

    /// <summary>Whether a call has a result to read: only an operation that succeeded or failed keeps a receipt.</summary>
    public static bool HasResult(ConversationCallBody call) =>
        call is not null && call.Operation is not null && call.Outcome is CallOutcomes.Done or CallOutcomes.Failed;

    /// <summary>One call's result read page by page up to <see cref="MostRead"/> characters: its first page, the text, and whether all of it was read.</summary>
    public static async Task<(CallResultBody First, string Text, bool Whole)> ReadAsync(HostLink link, SessionId session, TurnId? turn, int? request, string callId, CancellationToken cancellationToken)
    {
        CallResultBody first = await link.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(session, callId, turn, request), cancellationToken).ConfigureAwait(false);
        var text = new StringBuilder(first.Text);
        CallResultBody page = first;
        while (page.NextOffset is { } next && text.Length < MostRead)
        {
            page = await link.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(session, callId, first.TurnId, first.Request, next), cancellationToken).ConfigureAwait(false);
            text.Append(page.Text);
        }

        return (first, text.ToString(), page.NextOffset is null);
    }

    /// <summary>
    /// The recorded data as text: each member of a JSON object on its line, <c>name: value</c>, a text that holds line breaks under its
    /// name on lines of its own; anything else as it is.
    /// </summary>
    public static string Render(string data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0)
        {
            return string.Empty;
        }

        try
        {
            using var document = JsonDocument.Parse(data);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return data;
            }

            var text = new StringBuilder();
            foreach (JsonProperty member in document.RootElement.EnumerateObject())
            {
                text.Append(member.Name).Append(':');
                if (member.Value.ValueKind == JsonValueKind.String)
                {
                    string value = (member.Value.GetString() ?? string.Empty).ReplaceLineEndings("\n").TrimEnd('\n');
                    text.Append(value.Contains('\n', StringComparison.Ordinal) ? "\n" : " ").Append(value).Append('\n');
                }
                else
                {
                    text.Append(' ').Append(member.Value.GetRawText()).Append('\n');
                }
            }

            return text.ToString().TrimEnd('\n');
        }
        catch (JsonException)
        {
            return data;
        }
    }

    /// <summary>
    /// <paramref name="text"/> whole when it is short, else its first <see cref="Head"/> and last <see cref="Tail"/> characters, each cut
    /// at a line break when one is near; <paramref name="more"/> names the command that prints all of it.
    /// </summary>
    public static string Bounded(string text, string more)
    {
        if (Split(text) is not { } parts)
        {
            return text;
        }

        int cut = text.Length - parts.Head.Length - parts.Tail.Length;
        return string.Create(CultureInfo.InvariantCulture, $"{parts.Head.TrimEnd('\n')}\n[... {cut:N0} characters cut here; {more} prints all of it ...]\n{parts.Tail}");
    }

    /// <summary>
    /// The first <see cref="Head"/> and last <see cref="Tail"/> characters of <paramref name="text"/>, each cut at a line break when one is
    /// near and never inside a surrogate pair; null when the text is short enough to show whole.
    /// </summary>
    public static (string Head, string Tail)? Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= Head + Tail + 200)
        {
            return null;
        }

        int headEnd = text.LastIndexOf('\n', Head);
        headEnd = headEnd >= Head / 2 ? headEnd : Head;
        int tailStart = text.IndexOf('\n', text.Length - Tail);
        tailStart = tailStart >= 0 && tailStart < text.Length - (Tail / 2) ? tailStart + 1 : text.Length - Tail;
        headEnd -= char.IsHighSurrogate(text[headEnd - 1]) ? 1 : 0;
        tailStart += char.IsLowSurrogate(text[tailStart]) ? 1 : 0;
        return (text[..headEnd], text[tailStart..]);
    }
}
