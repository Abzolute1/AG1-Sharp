using Ag1.Domain.Secrets;

namespace Ag1.Contracts.Model;

/// <summary>
/// What a recorded answer becomes before it is written (P5.4 contract 11; plan revision 66,
/// design notes C2). Each run of adjacent text, thinking or same-call argument deltas is
/// joined into one event, since a key in an answer is almost always split across deltas; the Kernel puts an answer
/// together from the concatenation of its deltas, so the joined answer is the same answer. Then every string of every
/// event passes the redactor. Last, each channel is joined across the events of other kinds between its pieces and
/// asked of the redactor again; a channel that still holds anything the redactor removes is written whole as
/// <see cref="Redactor.Mark"/>.
/// </summary>
public static class TranscriptRedaction
{
    /// <summary>The answer as it is written, and whether redaction changed anything in it (joining is no change).</summary>
    public static (IReadOnlyList<ModelEvent> Events, bool Changed) Apply(IReadOnlyList<ModelEvent> events, Redactor redactor)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(redactor);
        List<ModelEvent> written = Join(events);
        bool changed = false;
        for (int index = 0; index < written.Count; index++)
        {
            ModelEvent redacted = Redact(written[index], redactor);
            changed |= redacted != written[index];
            written[index] = redacted;
        }

        foreach (string channel in written.Select(ChannelOf).OfType<string>().Distinct(StringComparer.Ordinal).ToArray())
        {
            string joined = string.Concat(written.Where(one => string.Equals(ChannelOf(one), channel, StringComparison.Ordinal)).Select(ContentOf));
            if (!string.Equals(redactor.Redact(joined), joined, StringComparison.Ordinal))
            {
                for (int index = 0; index < written.Count; index++)
                {
                    if (string.Equals(ChannelOf(written[index]), channel, StringComparison.Ordinal))
                    {
                        written[index] = Blank(written[index]);
                    }
                }

                changed = true;
            }
        }

        return (written, changed);
    }

    /// <summary>The events with each run of adjacent deltas of one kind, and of one call, joined into one.</summary>
    private static List<ModelEvent> Join(IReadOnlyList<ModelEvent> events)
    {
        var joined = new List<ModelEvent>(events.Count);
        int start = 0;
        while (start < events.Count)
        {
            int end = start + 1;
            while (end < events.Count && SameRun(events[start], events[end]))
            {
                end++;
            }

            joined.Add(end - start == 1 ? events[start] : Joined(events, start, end));
            start = end;
        }

        return joined;
    }

    private static bool SameRun(ModelEvent first, ModelEvent next) => (first, next) switch
    {
        (TextDelta, TextDelta) or (ThinkingDelta, ThinkingDelta) => true,
        (ToolCallArgsDelta a, ToolCallArgsDelta b) => string.Equals(a.Id, b.Id, StringComparison.Ordinal),
        _ => false,
    };

    private static ModelEvent Joined(IReadOnlyList<ModelEvent> events, int start, int end)
    {
        string text = string.Concat(Enumerable.Range(start, end - start).Select(index => ContentOf(events[index])));
        return events[start] switch
        {
            TextDelta => new TextDelta(text),
            ThinkingDelta => new ThinkingDelta(text),
            ToolCallArgsDelta delta => new ToolCallArgsDelta(delta.Id, text),
            _ => throw new InvalidOperationException("Only deltas are joined."),
        };
    }

    /// <summary>The event with every string it carries redacted.</summary>
    private static ModelEvent Redact(ModelEvent one, Redactor redactor) => one switch
    {
        TextDelta text => new TextDelta(redactor.Redact(text.Text)),
        ThinkingDelta thinking => new ThinkingDelta(redactor.Redact(thinking.Text)),
        ToolCallStart start => new ToolCallStart(redactor.Redact(start.Id), redactor.Redact(start.Name)),
        ToolCallArgsDelta delta => new ToolCallArgsDelta(redactor.Redact(delta.Id), redactor.Redact(delta.Delta)),
        ToolCallEnd end => new ToolCallEnd(redactor.Redact(end.Id)),
        ThinkingSignature signed => new ThinkingSignature(redactor.Redact(signed.Signature)),
        OpaqueContent opaque => opaque with { Json = redactor.Redact(opaque.Json) },
        Error error => error with { Code = redactor.Redact(error.Code) },
        _ => one,
    };

    /// <summary>The channel an event's content belongs to; null for an event that carries none.</summary>
    private static string? ChannelOf(ModelEvent one) => one switch
    {
        TextDelta => "text",
        ThinkingDelta => "thinking",
        ToolCallArgsDelta delta => "arguments " + delta.Id,
        ThinkingSignature => "signature",
        OpaqueContent => "opaque",
        _ => null,
    };

    private static string ContentOf(ModelEvent one) => one switch
    {
        TextDelta text => text.Text,
        ThinkingDelta thinking => thinking.Text,
        ToolCallArgsDelta delta => delta.Delta,
        ThinkingSignature signed => signed.Signature,
        OpaqueContent opaque => opaque.Json,
        _ => string.Empty,
    };

    private static ModelEvent Blank(ModelEvent one) => one switch
    {
        TextDelta => new TextDelta(Redactor.Mark),
        ThinkingDelta => new ThinkingDelta(Redactor.Mark),
        ToolCallArgsDelta delta => delta with { Delta = Redactor.Mark },
        ThinkingSignature => new ThinkingSignature(Redactor.Mark),
        OpaqueContent opaque => opaque with { Json = Redactor.Mark },
        _ => one,
    };
}
