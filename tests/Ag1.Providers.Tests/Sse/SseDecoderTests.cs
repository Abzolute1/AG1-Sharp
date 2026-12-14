using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Providers.Sse;
using Ag1.Testing;
using Ag1.Testing.Providers;

namespace Ag1.Providers.Tests.Sse;

/// <summary>
/// The SSE decoder (design spec P5.4 contract 4, AC-5.03, AC-5.04 at the SSE level; plan revision 61,
/// design notes C4): every provider fixture decodes to the events stated beside it, and ends as stated,
/// whether it arrives whole or in 1-byte, 7-byte or seeded random chunks; the format's edge cases; the 2 MiB bound.
/// </summary>
public sealed class SseDecoderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string, string> Fixtures()
    {
        var data = new TheoryData<string, string, string>();
        foreach (string folder in (string[])["anthropic", "openai"])
        {
            foreach (string path in Directory.GetFiles(RepositoryPaths.Fixture("providers", folder), "*.sse").Order(StringComparer.Ordinal))
            {
                foreach (string delivery in (string[])["whole", "1", "7", "random"])
                {
                    data.Add(folder, Path.GetFileNameWithoutExtension(path), delivery);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task Every_fixture_decodes_to_its_stated_events_however_it_is_chunked(string folder, string name, string delivery)
    {
        string path = RepositoryPaths.Fixture("providers", folder, name + ".sse");
        using JsonDocument expected = JsonDocument.Parse(await File.ReadAllTextAsync(path[..^4] + ".sse-events.json", Ct));
        var random = new SeededRandomSource(20261120);
        Func<int> chunks = delivery switch
        {
            "whole" => static () => int.MaxValue,
            "random" => () => random.NextInt(1, 300),
            _ => () => int.Parse(delivery, System.Globalization.CultureInfo.InvariantCulture),
        };

        var decoder = new SseDecoder();
        var events = new List<SseEvent>();
        Exception? failed = null;
        PipeReader reader = PipeReader.Create(new ChunkedStream(await File.ReadAllBytesAsync(path, Ct), chunks), new StreamPipeReaderOptions(bufferSize: 4096, minimumReadSize: 1));
        try
        {
            await foreach (SseEvent one in decoder.ReadAsync(reader, Ct))
            {
                events.Add(one);
            }
        }
        catch (SseProtocolException protocol)
        {
            failed = protocol;
        }
        finally
        {
            await reader.CompleteAsync();
        }

        Assert.Equal(Stated(expected.RootElement.GetProperty("events")), events);
        string end = expected.RootElement.GetProperty("end").GetString()!;
        if (string.Equals(end, "error", StringComparison.Ordinal))
        {
            Assert.Equal(expected.RootElement.GetProperty("error").GetString(), Assert.IsType<SseProtocolException>(failed).Code.Value);
        }
        else
        {
            Assert.Null(failed);
            Assert.Equal(string.Equals(end, "complete", StringComparison.Ordinal) ? SseEnd.Complete : SseEnd.Truncated, decoder.End);
        }
    }

    [Fact]
    public void There_are_at_least_25_fixtures_for_each_protocol_and_each_has_its_stated_events()
    {
        foreach (string folder in (string[])["anthropic", "openai"])
        {
            string[] streams = Directory.GetFiles(RepositoryPaths.Fixture("providers", folder), "*.sse");
            Assert.True(streams.Length >= 25, $"{folder} has {streams.Length} fixtures");
            Assert.All(streams, static stream => Assert.True(File.Exists(stream[..^4] + ".sse-events.json"), stream));
        }
    }

    [Fact]
    public async Task Fields_follow_the_event_stream_format()
    {
        const string Stream =
            "data\n\n"                               // a field without a colon has an empty value
            + "data:  two spaces\n\n"                // one space is dropped, the next is kept
            + "event: named\n\n"                     // no data: not dispatched, and the name does not carry over
            + "data: after\n\n"
            + "id: one\nretry: 15x\ndata: a\n\n"     // a retry with a non-digit is ignored
            + "id: bad\0id\nretry: 250\ndata: b\n\n" // an id with NUL is ignored, the earlier one stays
            + "colour: blue\nevent:\ndata: c\n\n"    // an unknown field is ignored; an empty event name is the empty name
            + "data: x\ndata:\ndata: y\n\n";         // an empty data line keeps its place
        (List<SseEvent> events, SseDecoder decoder) = await DecodeAsync(Encoding.UTF8.GetBytes(Stream));

        Assert.Equal(
            [
                new SseEvent("message", string.Empty),
                new SseEvent("message", " two spaces"),
                new SseEvent("message", "after"),
                new SseEvent("message", "a", "one"),
                new SseEvent("message", "b", "one", 250),
                new SseEvent(string.Empty, "c", "one"),
                new SseEvent("message", "x\n\ny", "one"),
            ],
            events);
        Assert.Equal(SseEnd.Complete, decoder.End);
        Assert.Equal(3, decoder.Ignored);
    }

    [Fact]
    public async Task A_bom_is_skipped_only_at_the_start_and_a_crlf_split_across_reads_is_one_line_end()
    {
        byte[] bom = [0xEF, 0xBB, 0xBF];
        (List<SseEvent> first, _) = await DecodeAsync([.. bom, .. "data: a\n\ndata: "u8, .. bom, .. "b\n\n"u8]);
        (List<SseEvent> split, SseDecoder decoder) = await DecodeAsync("data: a\r\n\r\ndata: b\r\n\r\n"u8.ToArray(), static () => 1);

        Assert.Equal([new SseEvent("message", "a"), new SseEvent("message", "﻿b")], first);
        Assert.Equal([new SseEvent("message", "a"), new SseEvent("message", "b")], split);
        Assert.Equal(SseEnd.Complete, decoder.End);
    }

    [Fact]
    public async Task A_stream_that_ends_on_a_comment_is_complete_and_one_that_ends_inside_an_event_is_truncated()
    {
        (_, SseDecoder comment) = await DecodeAsync("data: a\n\n: bye\n"u8.ToArray());
        (List<SseEvent> fields, SseDecoder open) = await DecodeAsync("data: a\n\nevent: b\ndata: b\n"u8.ToArray());
        (_, SseDecoder line) = await DecodeAsync("data: a\n\ndata: b"u8.ToArray());
        (_, SseDecoder empty) = await DecodeAsync([]);

        Assert.Equal((SseEnd.Complete, SseEnd.Truncated, SseEnd.Truncated, SseEnd.Complete), (comment.End, open.End, line.End, empty.End));
        Assert.Equal([new SseEvent("message", "a")], fields);
    }

    [Fact]
    public async Task An_event_or_a_line_of_more_than_2_MiB_is_refused_and_one_of_exactly_2_MiB_is_not()
    {
        string within = "data: " + new string('x', SseDecoder.MaxEventBytes - 7) + "\n";
        string over = "data: " + new string('x', SseDecoder.MaxEventBytes) + "\n\n";
        string unterminated = "data: " + new string('x', SseDecoder.MaxEventBytes + 1);
        string many = string.Concat(Enumerable.Repeat("data: " + new string('y', 1_000) + "\n", 2_200)) + "\n";

        (List<SseEvent> fits, _) = await DecodeAsync(Encoding.UTF8.GetBytes(within + "\n"));
        Ag1Exception line = await Assert.ThrowsAsync<SseProtocolException>(() => DecodeAsync(Encoding.UTF8.GetBytes(over)));
        Ag1Exception open = await Assert.ThrowsAsync<SseProtocolException>(() => DecodeAsync(Encoding.UTF8.GetBytes(unterminated)));
        Ag1Exception lines = await Assert.ThrowsAsync<SseProtocolException>(() => DecodeAsync(Encoding.UTF8.GetBytes(many)));

        Assert.Equal(SseDecoder.MaxEventBytes - 7, Assert.Single(fits).Data.Length);

        // A CRLF counts two bytes: the same event one byte over the bound with CRLF is refused, as with LF it fits.
        string crlf = "data: " + new string('x', SseDecoder.MaxEventBytes - 7) + "\r\n\r\n";
        await Assert.ThrowsAsync<SseProtocolException>(() => DecodeAsync(Encoding.UTF8.GetBytes(crlf)));
        Assert.All((Ag1Exception[])[line, open, lines], static refused => Assert.Equal(ErrorCodes.SseProtocol, refused.Code));
    }

    private static List<SseEvent> Stated(JsonElement events) =>
        [.. events.EnumerateArray().Select(static stated => new SseEvent(
            stated.GetProperty("event").GetString()!,
            stated.GetProperty("data").GetString()!,
            stated.TryGetProperty("id", out JsonElement id) ? id.GetString() : null,
            stated.TryGetProperty("retry", out JsonElement retry) ? retry.GetInt32() : null))];

    private static async Task<(List<SseEvent> Events, SseDecoder Decoder)> DecodeAsync(byte[] bytes, Func<int>? chunks = null)
    {
        var decoder = new SseDecoder();
        var events = new List<SseEvent>();
        PipeReader reader = PipeReader.Create(new ChunkedStream(bytes, chunks ?? (static () => 1_000_000)), new StreamPipeReaderOptions(bufferSize: 4096, minimumReadSize: 1));
        try
        {
            await foreach (SseEvent one in decoder.ReadAsync(reader, Ct))
            {
                events.Add(one);
            }
        }
        finally
        {
            await reader.CompleteAsync();
        }

        return (events, decoder);
    }
}
