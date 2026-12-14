using System.Runtime.CompilerServices;
using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;

namespace Ag1.Contracts.Tests.Model.Recorder;

/// <summary>
/// The transcript recorder (P5.4 contract 11; plan revision 66, design notes C1 to C3 and
/// C5): transcript v1 with a digest per request, adjacent deltas joined, every string redacted, digests dropped from the
/// first redacted line, early ends recorded with what came, and a failed write failing that request and every later one.
/// </summary>
public sealed class RecorderTests
{
    private const string Canary = "canary-value-123456";

    private static readonly ModelRequest First = new("system", [new UserMessage("hello")], [], MaxOutputTokens: 1_024, ModelEffort.Low);
    private static readonly ModelRequest Second = new("system", [new UserMessage("again")], [], MaxOutputTokens: 1_024, ModelEffort.Low);
    private static readonly ModelRequest Third = new("system", [new UserMessage("last")], [], MaxOutputTokens: 1_024, ModelEffort.Low);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_request_is_one_line_with_its_digest_after_a_header_of_seed_0()
    {
        var file = new MemoryFile();
        var model = Recorded(file, Answer(new TextDelta("one")), Answer(new TextDelta("two")));

        Assert.Equal([new TextDelta("one"), new Stop(StopReason.EndTurn)], await model.StreamAsync(First, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct));
        await model.StreamAsync(Second, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct);

        Assert.StartsWith("{\"format\":\"ag1s-transcript\",\"version\":1,\"seed\":0}\n", file.Text, StringComparison.Ordinal);
        Transcript recorded = Transcript.Parse(file.Text);
        Assert.Equal(0, recorded.Seed);
        Assert.Equal([ModelCodec.RequestDigest(First), ModelCodec.RequestDigest(Second)], recorded.Entries.Select(static entry => entry.ExpectRequestDigest));
        Assert.Equal(Answer(new TextDelta("one")), recorded.Entries[0].Respond);
        Assert.Equal(Answer(new TextDelta("two")), recorded.Entries[1].Respond);
        Assert.Equal([true, false], file.Opens);
    }

    [Fact]
    public async Task Adjacent_deltas_of_one_kind_and_one_call_are_joined_and_nothing_else_changes()
    {
        ModelEvent[] streamed =
        [
            new ThinkingDelta("a"), new ThinkingDelta("b"), new ThinkingSignature("s"), new ThinkingDelta("c"),
            new TextDelta("Hel"), new TextDelta("lo"),
            new ToolCallStart("c1", "read"), new ToolCallArgsDelta("c1", "{\"pa"), new ToolCallArgsDelta("c1", "th\":1}"),
            new ToolCallStart("c2", "ls"), new ToolCallArgsDelta("c2", "{}"), new ToolCallArgsDelta("c1", ""),
            new ToolCallEnd("c1"), new ToolCallEnd("c2"), new Usage(10, 2), new Stop(StopReason.ToolUse),
        ];
        var file = new MemoryFile();
        var model = Recorded(file, streamed);

        Assert.Equal(streamed, await model.StreamAsync(First, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct));

        TranscriptEntry entry = Assert.Single(Transcript.Parse(file.Text).Entries);
        Assert.Equal(ModelCodec.RequestDigest(First), entry.ExpectRequestDigest);
        Assert.Equal(
            [
                new ThinkingDelta("ab"), new ThinkingSignature("s"), new ThinkingDelta("c"), new TextDelta("Hello"),
                new ToolCallStart("c1", "read"), new ToolCallArgsDelta("c1", "{\"path\":1}"),
                new ToolCallStart("c2", "ls"), new ToolCallArgsDelta("c2", "{}"), new ToolCallArgsDelta("c1", ""),
                new ToolCallEnd("c1"), new ToolCallEnd("c2"), new Usage(10, 2), new Stop(StopReason.ToolUse),
            ],
            entry.Respond);
    }

    [Fact]
    public async Task A_told_value_and_a_key_shape_split_across_deltas_are_removed_and_digests_end_there()
    {
        var file = new MemoryFile();
        var model = Recorded(
            file,
            Answer(new TextDelta("clean")),
            Answer(new TextDelta("the key is canary-va"), new TextDelta("lue-123456, and sk-ant-abc"), new TextDelta("defghijk too")),
            Answer(new TextDelta("clean again")));

        foreach (ModelRequest request in new[] { First, Second, Third })
        {
            await model.StreamAsync(request, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct);
        }

        Assert.DoesNotContain(Canary, file.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-ant-", file.Text, StringComparison.Ordinal);
        Transcript recorded = Transcript.Parse(file.Text);
        Assert.Equal([ModelCodec.RequestDigest(First), null, null], recorded.Entries.Select(static entry => entry.ExpectRequestDigest));
        Assert.Equal(Answer(new TextDelta("the key is [redacted], and [redacted] too")), recorded.Entries[1].Respond);
        Assert.Equal(Answer(new TextDelta("clean again")), recorded.Entries[2].Respond);
    }

    public static TheoryData<ModelEvent, ModelEvent> SecretInEachString => new()
    {
        { new ThinkingDelta($"x {Canary}"), new ThinkingDelta("x [redacted]") },
        { new ThinkingSignature($"sig{Canary}"), new ThinkingSignature("sig[redacted]") },
        { new OpaqueContent($"{{\"k\":\"{Canary}\"}}", Boundary: true), new OpaqueContent("{\"k\":\"[redacted]\"}", Boundary: true) },
        { new Error(ErrorClass.External, Canary, RetryAfterMs: 5), new Error(ErrorClass.External, "[redacted]", RetryAfterMs: 5) },
    };

    [Theory]
    [MemberData(nameof(SecretInEachString))]
    public async Task Every_string_an_event_carries_is_redacted(ModelEvent streamed, ModelEvent written)
    {
        var file = new MemoryFile();
        await Recorded(file, [streamed]).StreamAsync(First, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct);

        TranscriptEntry entry = Assert.Single(Transcript.Parse(file.Text).Entries);
        Assert.Equal([written], entry.Respond);
        Assert.Null(entry.ExpectRequestDigest);
    }

    [Fact]
    public async Task A_tool_call_s_id_name_and_arguments_are_redacted()
    {
        var file = new MemoryFile();
        ModelEvent[] streamed = [new ToolCallStart($"id{Canary}", $"name{Canary}"), new ToolCallArgsDelta($"id{Canary}", $"{{\"a\":\"{Canary}\"}}"), new ToolCallEnd($"id{Canary}"), new Stop(StopReason.ToolUse)];
        await Recorded(file, streamed).StreamAsync(First, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct);

        TranscriptEntry entry = Assert.Single(Transcript.Parse(file.Text).Entries);
        Assert.Equal(
            [new ToolCallStart("id[redacted]", "name[redacted]"), new ToolCallArgsDelta("id[redacted]", "{\"a\":\"[redacted]\"}"), new ToolCallEnd("id[redacted]"), new Stop(StopReason.ToolUse)],
            entry.Respond);
    }

    [Fact]
    public async Task A_value_split_by_an_event_of_another_kind_blanks_its_whole_channel()
    {
        var file = new MemoryFile();
        ModelEvent[] streamed =
        [
            new TextDelta("before canary-va"), new ToolCallStart("c1", "read"), new ToolCallArgsDelta("c1", "{}"),
            new ToolCallEnd("c1"), new TextDelta("lue-123456 after"), new Stop(StopReason.ToolUse),
        ];
        await Recorded(file, streamed).StreamAsync(First, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct);

        TranscriptEntry entry = Assert.Single(Transcript.Parse(file.Text).Entries);
        Assert.Null(entry.ExpectRequestDigest);
        Assert.Equal(
            [
                new TextDelta("[redacted]"), new ToolCallStart("c1", "read"), new ToolCallArgsDelta("c1", "{}"),
                new ToolCallEnd("c1"), new TextDelta("[redacted]"), new Stop(StopReason.ToolUse),
            ],
            entry.Respond);
    }

    [Fact]
    public async Task Arguments_of_one_call_split_by_another_call_blank_that_call_s_arguments_alone()
    {
        var file = new MemoryFile();
        ModelEvent[] streamed =
        [
            new ToolCallStart("c1", "read"), new ToolCallStart("c2", "ls"), new ToolCallArgsDelta("c1", "{\"p\":\"canary-va"),
            new ToolCallArgsDelta("c2", "{}"), new ToolCallArgsDelta("c1", "lue-123456\"}"), new ToolCallEnd("c1"), new ToolCallEnd("c2"),
            new Stop(StopReason.ToolUse),
        ];
        await Recorded(file, streamed).StreamAsync(First, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct);

        TranscriptEntry entry = Assert.Single(Transcript.Parse(file.Text).Entries);
        Assert.DoesNotContain(Canary, file.Text, StringComparison.Ordinal);
        Assert.Equal(
            [
                new ToolCallStart("c1", "read"), new ToolCallStart("c2", "ls"), new ToolCallArgsDelta("c1", "[redacted]"),
                new ToolCallArgsDelta("c2", "{}"), new ToolCallArgsDelta("c1", "[redacted]"), new ToolCallEnd("c1"), new ToolCallEnd("c2"),
                new Stop(StopReason.ToolUse),
            ],
            entry.Respond);
    }

    [Fact]
    public async Task A_response_that_fails_is_recorded_with_what_came_and_its_failure_stands()
    {
        var file = new MemoryFile();
        var model = new RecordingModelProvider(new FailingModel([new TextDelta("part"), new TextDelta("ial")]), file.Open, NewRedactor());

        ProviderException failed = await Assert.ThrowsAsync<ProviderException>(async () => await model.StreamAsync(First, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct));

        Assert.Equal(ErrorCodes.ProviderTransferFailed, failed.Code);
        TranscriptEntry entry = Assert.Single(Transcript.Parse(file.Text).Entries);
        Assert.Equal(ModelCodec.RequestDigest(First), entry.ExpectRequestDigest);
        Assert.Equal([new TextDelta("partial")], entry.Respond);
    }

    [Fact]
    public async Task A_response_its_consumer_leaves_is_recorded_with_what_came()
    {
        var file = new MemoryFile();
        var model = Recorded(file, Answer(new TextDelta("one"), new TextDelta("two")));

        await foreach (ModelEvent one in model.StreamAsync(First, ProviderProfile.LocalDefault, Ct))
        {
            Assert.Equal(new TextDelta("one"), one);
            break;
        }

        TranscriptEntry entry = Assert.Single(Transcript.Parse(file.Text).Entries);
        Assert.Equal([new TextDelta("one")], entry.Respond);
    }

    [Fact]
    public async Task A_line_that_cannot_be_written_fails_its_request_and_every_later_one_without_asking_the_model()
    {
        var file = new MemoryFile { FailFrom = 2 };
        var inner = new TranscriptModelProvider(new Transcript(1, [new TranscriptEntry(null, Answer(new TextDelta("one"))), new TranscriptEntry(null, Answer(new TextDelta("two"))), new TranscriptEntry(null, Answer(new TextDelta("three")))]), strict: false);
        var model = new RecordingModelProvider(inner, file.Open, NewRedactor());

        await model.StreamAsync(First, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct);
        ProviderException second = await Assert.ThrowsAsync<ProviderException>(async () => await model.StreamAsync(Second, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct));
        ProviderException third = Assert.Throws<ProviderException>(() => model.StreamAsync(Third, ProviderProfile.LocalDefault, Ct));

        Assert.Equal((ErrorCodes.TranscriptRecordFailed, ErrorCodes.TranscriptRecordFailed), (second.Code, third.Code));
        Assert.IsType<IOException>(second.InnerException);
        Assert.Equal(2, inner.RequestsServed);
        Assert.Single(Transcript.Parse(file.Text).Entries);
    }

    [Fact]
    public async Task A_line_of_an_early_end_that_cannot_be_written_fails_the_next_request()
    {
        var file = new MemoryFile { FailFrom = 1 };
        var model = Recorded(file, Answer(new TextDelta("one"), new TextDelta("two")), Answer(new TextDelta("three")));

        await foreach (ModelEvent one in model.StreamAsync(First, ProviderProfile.LocalDefault, Ct))
        {
            break;
        }

        ProviderException next = Assert.Throws<ProviderException>(() => model.StreamAsync(Second, ProviderProfile.LocalDefault, Ct));
        Assert.Equal(ErrorCodes.TranscriptRecordFailed, next.Code);
        Assert.Equal(string.Empty, file.Text);
    }

    [Fact]
    public async Task A_response_that_ends_after_a_line_failed_is_refused_its_line_so_the_recording_has_no_gap()
    {
        var file = new MemoryFile { FailOn = [1] };
        var model = Recorded(file, Answer(new TextDelta("one")), Answer(new TextDelta("two")));

        IAsyncEnumerator<ModelEvent> earlier = model.StreamAsync(First, ProviderProfile.LocalDefault, Ct).GetAsyncEnumerator(Ct);
        try
        {
            Assert.True(await earlier.MoveNextAsync());
            ProviderException later = await Assert.ThrowsAsync<ProviderException>(async () => await model.StreamAsync(Second, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct));
            ProviderException refused = await Assert.ThrowsAsync<ProviderException>(async () =>
            {
                while (await earlier.MoveNextAsync())
                {
                }
            });

            Assert.Equal((ErrorCodes.TranscriptRecordFailed, ErrorCodes.TranscriptRecordFailed), (later.Code, refused.Code));
        }
        finally
        {
            await earlier.DisposeAsync();
        }

        Assert.Equal(string.Empty, file.Text);
        Assert.Single(file.Opens);
    }

    [Fact]
    public async Task The_model_s_own_stream_is_disposed_whether_the_response_ends_or_is_left()
    {
        var inner = new DisposalModel();
        var model = new RecordingModelProvider(inner, new MemoryFile().Open, NewRedactor());

        await model.StreamAsync(First, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct);
        await foreach (ModelEvent _ in model.StreamAsync(Second, ProviderProfile.LocalDefault, Ct))
        {
            break;
        }

        Assert.Equal(2, inner.Disposed);
    }

    private static ModelEvent[] Answer(params ModelEvent[] events) => [.. events, new Stop(StopReason.EndTurn)];

    private static Redactor NewRedactor()
    {
        var redactor = new Redactor();
        using var canary = new SecretValue(Canary);
        Assert.True(redactor.Tell(canary));
        return redactor;
    }

    private static RecordingModelProvider Recorded(MemoryFile file, params ModelEvent[][] answers) =>
        new(new TranscriptModelProvider(new Transcript(1, [.. answers.Select(static answer => new TranscriptEntry(null, answer))]), strict: false), file.Open, NewRedactor());

    /// <summary>A recording in memory: each stream it opens adds what was written to it when it is disposed.</summary>
    private sealed class MemoryFile
    {
        private readonly StringBuilder _text = new();

        /// <summary>The number of the first open that fails, from 1; 0 for none.</summary>
        public int FailFrom { get; init; }

        /// <summary>The numbers of the opens that fail, from 1.</summary>
        public IReadOnlyCollection<int> FailOn { get; init; } = [];

        public List<bool> Opens { get; } = [];

        public string Text => _text.ToString();

        public Stream Open(bool create)
        {
            Opens.Add(create);
            if ((FailFrom > 0 && Opens.Count >= FailFrom) || FailOn.Contains(Opens.Count))
            {
                throw new IOException("The disk is full.");
            }

            return new Appending(_text);
        }

        private sealed class Appending(StringBuilder text) : MemoryStream
        {
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    text.Append(Encoding.UTF8.GetString(ToArray()));
                }

                base.Dispose(disposing);
            }
        }
    }

    /// <summary>A model that counts how often the stream it gave was disposed.</summary>
    private sealed class DisposalModel : IModelProvider<ModelRequest, ModelEvent>
    {
        public int Disposed { get; private set; }

        public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken) => StreamCoreAsync(cancellationToken);

        private async IAsyncEnumerable<ModelEvent> StreamCoreAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            try
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return new TextDelta("one");
                yield return new Stop(StopReason.EndTurn);
            }
            finally
            {
                Disposed++;
            }
        }
    }

    /// <summary>A model that sends some events and then fails as a transfer would.</summary>
    private sealed class FailingModel(IReadOnlyList<ModelEvent> before) : IModelProvider<ModelRequest, ModelEvent>
    {
        public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken) => StreamCoreAsync(cancellationToken);

        private async IAsyncEnumerable<ModelEvent> StreamCoreAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (ModelEvent one in before)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return one;
            }

            throw new ProviderException(ErrorCodes.ProviderTransferFailed, "The connection was reset.");
        }
    }
}
