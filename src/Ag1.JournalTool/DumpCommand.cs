using System.CommandLine;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;

namespace Ag1.JournalTool;

/// <summary>
/// <c>dump &lt;dir&gt; [--from &lt;seq&gt;] [--to &lt;seq&gt;] [--stream &lt;id&gt;]</c>: writes events as JSON Lines on
/// standard output, one object per event, with the payload embedded exactly as stored.
/// </summary>
internal static class DumpCommand
{
    private const int PageSize = 1024;

    public static Command Create()
    {
        var directory = new Argument<string>("dir") { Description = "The journal directory." };
        var from = new Option<long>("--from") { Description = "The first sequence number to write.", DefaultValueFactory = static _ => 1 };
        var to = new Option<long>("--to") { Description = "The last sequence number to write.", DefaultValueFactory = static _ => long.MaxValue };
        var stream = new Option<string?>("--stream") { Description = "Write only the events of this stream, for example 'journal' or 'session/ses_...'." };
        var command = new Command("dump", "Write events as JSON Lines.");
        command.Arguments.Add(directory);
        command.Options.Add(from);
        command.Options.Add(to);
        command.Options.Add(stream);
        command.SetAction((parseResult, cancellationToken) => RunAsync(
            parseResult.GetValue(directory)!,
            Math.Max(parseResult.GetValue(from), 1),
            parseResult.GetValue(to),
            parseResult.GetValue(stream),
            cancellationToken));
        return command;
    }

    private static async Task<int> RunAsync(string directory, long from, long to, string? streamText, CancellationToken cancellationToken)
    {
        StreamId? stream = null;
        if (streamText is not null)
        {
            if (!StreamId.TryParse(streamText, out StreamId parsed))
            {
                await Console.Error.WriteLineAsync("A stream is 'journal' or 'session/<sessionId>'.");
                return ExitCodes.Failure;
            }

            stream = parsed;
        }

        try
        {
            JournalReader reader = SqliteJournal.OpenReader(directory);
            await using (reader.ConfigureAwait(false))
            {
                using Stream output = Console.OpenStandardOutput();
                long next = from;
                while (next <= to)
                {
                    IReadOnlyList<JournalEvent> page = await reader.ReadAsync(new Seq(next), PageSize, cancellationToken).ConfigureAwait(false);
                    foreach (JournalEvent stored in page.Where(e => e.Seq.Value <= to && (stream is null || e.Stream == stream)))
                    {
                        WriteEvent(output, stored);
                    }

                    if (page.Count < PageSize)
                    {
                        break;
                    }

                    next = page[^1].Seq.Value + 1;
                }
            }

            return ExitCodes.Success;
        }
        catch (JournalException error)
        {
            await Console.Error.WriteLineAsync($"{error.Code}: {error.Message}");
            return ExitCodes.Unreadable;
        }
    }

    private static void WriteEvent(Stream output, JournalEvent stored)
    {
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteNumber("seq", stored.Seq.Value);
            writer.WriteString("eventId", stored.Id.ToString());
            writer.WriteNumber("epoch", stored.Epoch.Value);
            writer.WriteString("stream", stored.Stream.Value);
            writer.WriteNumber("streamSeq", stored.StreamSeq);
            writer.WriteString("type", stored.Type);
            writer.WriteNumber("schemaVer", stored.SchemaVersion);
            writer.WriteString("occurredUtc", UtcTimestamp.ToText(stored.OccurredUtc));
            if (stored.CausationId is { } causation)
            {
                writer.WriteString("causationId", causation.ToString());
            }

            if (stored.CorrelationId is { } correlation)
            {
                writer.WriteString("correlationId", correlation);
            }

            writer.WritePropertyName("payload");
            writer.WriteRawValue(stored.Payload.Span, skipInputValidation: false);
            writer.WriteString("payloadSha256", stored.PayloadSha256.ToString());
            writer.WriteString("prevHash", stored.PrevHash.ToString());
            writer.WriteString("hash", stored.Hash.ToString());
            writer.WriteEndObject();
        }

        output.WriteByte((byte)'\n');
    }
}
