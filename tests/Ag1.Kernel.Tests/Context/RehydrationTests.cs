using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Rehydrated pages (plan revision 55, E3; AC-4.27): a page read back from an artifact is linked to that artifact and
/// records no new one, and under pressure it becomes the "prior read evicted" stub, which names the artifact and the
/// page; after a restart a page is linked again the same way.
/// </summary>
public sealed class RehydrationTests
{
    /// <summary>Small reads after the page: below the size a result can be reduced from, so the page is what R1 takes.</summary>
    private const int Logs = 40;

    /// <summary>About the estimated tokens of a page of 16,384 bytes in its envelope.</summary>
    private const int PageTokens = 6_000;

    private static int _calls;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_page_read_back_records_no_artifact_and_is_reduced_to_the_prior_read_evicted_stub()
    {
        string notes = string.Empty;
        var model = new ReactiveModel([.. Page(requests => notes = ReactiveModel.Ids(requests[^1], "art")[0]), .. Reads()]);
        await using KernelBench bench = await CreateAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("read the notes again, then the logs", Ct);

        // Within the turn the view only grew (context pass 2B); the next prompt finds it above its ceiling and rewrites it.
        await session.PromptAsync("and now", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        AssertNoArtifactOfThePage(events);
        AssertEvicted(model.Requests, notes, events);
    }

    [Fact]
    public async Task After_a_restart_a_page_is_linked_again_to_the_artifact_it_came_from()
    {
        string notes = string.Empty;
        var model = new ReactiveModel([.. Page(requests => notes = ReactiveModel.Ids(requests[^1], "art")[0]), _ => ModelScript.Say("Read."), .. Reads()]);
        await using KernelBench bench = await CreateAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("read the notes again", Ct);
        Assert.DoesNotContain(StubText.PageHeader, Sent(model.Requests[^1]), StringComparison.Ordinal);

        await bench.CrashAndRestartAsync();
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("now the logs", Ct);
        await reopened.PromptAsync("and now", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        AssertNoArtifactOfThePage(events);
        AssertEvicted(model.Requests, notes, events);
    }

    [Theory]
    [InlineData("artifact art_00000000000000000000000000000405: bytes 0 to 16384 of 57344; next offset 16384\nline", true, 0L, 16384L, 57344L)]
    [InlineData("artifact art_00000000000000000000000000000405: bytes 40000 to 57344 of 57344; the end\nline", true, 40000L, 17344L, 57344L)]
    [InlineData("artifact art_00000000000000000000000000000405: bytes 0 to 16384 of 57344", false, 0L, 0L, 0L)]
    [InlineData("artifact art_00000000000000000000000000000405: bytes 9 to 8 of 57344; the end\nline", false, 0L, 0L, 0L)]
    [InlineData("artifact art_00000000000000000000000000000405: bytes 0 to 60000 of 57344; the end\nline", false, 0L, 0L, 0L)]
    [InlineData("{\"artifacts\":[]}", false, 0L, 0L, 0L)]
    [InlineData(" artifact art_00000000000000000000000000000405: bytes 0 to 16384 of 57344; the end\nline", false, 0L, 0L, 0L)]
    public void A_page_is_known_by_the_first_line_the_read_action_writes(string content, bool page, long offset, long bytes, long total)
    {
        Assert.Equal(page, Kernel.Context.ArtifactLinker.PageOf(content, out ArtifactId artifact, out PageRange? range));
        Assert.Equal(page ? new PageRange(offset, bytes, total) : null, range);
        Assert.Equal(page ? "art_00000000000000000000000000000405" : null, page ? artifact.ToString() : null);
    }

    [Fact]
    public void A_page_that_names_no_artifact_of_the_session_is_linked_as_any_result_is()
    {
        var ids = new Testing.SequentialIdSource();
        var record = new SessionRecord(new SessionId(1));
        var linker = new Kernel.Context.ArtifactLinker(record, Tools.Catalog.ToolCatalog.CreateDefault(), ids);
        string content = "artifact art_00000000000000000000000000000405: bytes 0 to 2048 of 4096; next offset 2048\n" + new string('x', 2_048);
        var result = new ResultItem(3, new ToolResultMessage("c1", content, IsError: false), "artifact", OperationId.New(ids), content.Length, 8_192);
        var pending = new Kernel.Context.PendingRecords([]);

        ResultItem linked = linker.Link(result, content, file: null, pending);

        // No such artifact: the page is not taken for one, and its text gets an artifact of its own.
        Assert.Null(linked.Stored!.Page);
        Assert.Single(pending.Artifacts.OfType<ArtifactRecorded>());
        Assert.Null(linker.Rehydrated(3, new ToolResultMessage("c1", "<untrusted source=\"tool:read\" op=\"x\">\n" + content + "\n</untrusted boundary=\"b\">", IsError: false), 8_192));
    }

    [Fact]
    public void Only_a_recorded_result_of_the_artifact_tool_is_taken_for_a_page_after_a_restart()
    {
        var ids = new Testing.SequentialIdSource();
        var record = new SessionRecord(new SessionId(1));
        record.Shelf.Apply(new ArtifactRecorded(ArtifactId.Parse("art_00000000000000000000000000000405"), ArtifactKind.Result, Domain.Primitives.Sha256Digest.Compute([1]), 4_096, "read"), DateTimeOffset.UnixEpoch);
        var linker = new Kernel.Context.ArtifactLinker(record, Tools.Catalog.ToolCatalog.CreateDefault(), ids);
        string content = "artifact art_00000000000000000000000000000405: bytes 0 to 2048 of 4096; next offset 2048\n" + new string('x', 2_048);
        OperationId operation = OperationId.New(ids);

        ResultItem? page = linker.Rehydrated(3, Wrapped("tool:artifact", operation, content), 8_192);

        Assert.Equal(new PageRange(0, 2_048, 4_096), page?.Stored?.Page);
        Assert.Equal(operation, page!.OperationId);
        Assert.Null(linker.Rehydrated(3, Wrapped("tool:read", operation, content), 8_192));
        Assert.Null(linker.Rehydrated(3, Wrapped("tool:artifact", operation, "artifact art_00000000000000000000000000000405: bytes 0 to 20 of 4096; next offset 20\nshort"), 8_192));
    }

    [Fact]
    public void The_stub_of_a_page_names_the_artifact_and_the_page_and_nothing_of_its_text()
    {
        string stub = StubText.For(new StubSource("art_00000000000000000000000000000405", "artifact", "artifact art_x: bytes 0 to 3 of 9; next offset 3\nabc", 52, "00", Page: new PageRange(3, 2048, 57344)));

        Assert.Equal(StubText.PageHeader + "\nartifact: art_00000000000000000000000000000405\npage: bytes 3 to 2051 of 57344\n" + StubText.PageRetrieval + "\n", stub);
    }

    private static async Task<KernelBench> CreateAsync(ReactiveModel model)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        // A target of the head, the page and 9,200 tokens: the page arrives under a quarter of it and is sent whole, and the logs read after it
        // bring the request over the target, so that the page is reduced (audit 2026-12-02, V4). The room is counted beside the head, so that a
        // tool or a sentence added to the head leaves the test as it was; it was a floor of four pages, which a larger head ate into. Checked on
        // 2026-12-03 with the head before the task tool's claims were added and with it.
        bench.Options = bench.Options with { Context = new CompilerOptions(HeadTokens.WindowFor(HeadTokens.Offered() + PageTokens + 9_200)) };
        bench.Tools.Files["notes.txt"] = Lines("notes", 2_000);
        for (int log = 1; log <= Logs; log++)
        {
            bench.Tools.Files[Log(log)] = Lines("log " + log.ToString(CultureInfo.InvariantCulture), 12);
        }

        return bench;
    }

    /// <summary>The notes read, their artifact listed, and a page of 16,384 bytes of it read back.</summary>
    private static Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] Page(Func<IReadOnlyList<ModelRequest>, string> found) =>
    [
        _ => Call("read", """{"path":"notes.txt"}"""),
        _ => Call("artifact", """{"op":"list"}"""),
        requests => Call("artifact", $$"""{"op":"read","id":"{{found(requests)}}","length":16384}"""),
    ];

    private static Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] Reads() =>
    [
        .. Enumerable.Range(1, Logs).Select(static log => (Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>)(_ => Call("read", "{\"path\":\"" + Log(log) + "\"}"))),
        _ => ModelScript.Say("Done."),
        _ => ModelScript.Say("Noted."),
    ];

    private static void AssertNoArtifactOfThePage(IReadOnlyList<EventPayload> events)
    {
        OperationId page = events.OfType<OpProposed>().Where(static proposed => proposed.Kind is "artifact").Select(static proposed => proposed.OperationId).Last();
        Assert.DoesNotContain(events.OfType<ArtifactRecorded>(), artifact => artifact.OperationId == page);
        Assert.DoesNotContain(events.OfType<ArtifactRecorded>(), static artifact => artifact.Tool is "artifact");
    }

    private static void AssertEvicted(IReadOnlyList<ModelRequest> requests, string notes, IReadOnlyList<EventPayload> events)
    {
        // Within a turn the view only grows (context pass 2B); the next prompt's rewrite reduces the page. It stands from then on as a
        // stub that names the artifact the page came from: the "prior read evicted" page stub, or, where that one rewrite went further
        // down the ladder at once, the evicted line, in the place of the page's own result (its envelope names the page's operation); or
        // its whole turn left the view into an archive.
        Assert.Empty(events.OfType<CompactionActivated>());
        OperationId page = events.OfType<OpProposed>().Where(static proposed => proposed.Kind is "artifact").Select(static proposed => proposed.OperationId).Last();
        if (requests[^1].Messages.OfType<ToolResultMessage>().SingleOrDefault(result => result.Content.Contains($"op=\"{page}\"", StringComparison.Ordinal)) is not { Content: var stub })
        {
            Assert.Contains(events.OfType<ContextReduced>().SelectMany(static reduced => reduced.Entries), entry => entry.Rung == Rung.SegmentArchived && string.Equals(entry.ArtifactId?.ToString(), notes, StringComparison.Ordinal));
            return;
        }

        Assert.StartsWith("<untrusted source=\"stub:artifact\" op=\"" + page + "\"", stub, StringComparison.Ordinal);
        Assert.Contains("artifact: " + notes + "\n", stub, StringComparison.Ordinal);
        if (stub.Contains(StubText.PageHeader, StringComparison.Ordinal))
        {
            Assert.Contains(StubText.PageHeader + "\nartifact: " + notes + "\npage: bytes 0 to 16384 of ", stub, StringComparison.Ordinal);
            Assert.Contains(StubText.PageRetrieval, stub, StringComparison.Ordinal);
        }

        // The page's ledger entry names the artifact the page came from, as the entry of the read it came from does: the notes are large
        // enough to be shaped as they arrived.
        Assert.Equal(2, events.OfType<ContextReduced>().SelectMany(static reduced => reduced.Entries).Where(entry => string.Equals(entry.ArtifactId?.ToString(), notes, StringComparison.Ordinal)).Select(static entry => entry.MessageSeq).Distinct().Count());
    }

    private static ToolResultMessage Wrapped(string source, OperationId operation, string content) =>
        new("c1", Kernel.Context.Envelope.Wrap(source, operation, content, "b0"), IsError: false);

    private static string Sent(ModelRequest request) => string.Concat(request.Messages.OfType<ToolResultMessage>().Select(static result => result.Content));

    private static string Log(int log) => "logs/" + log.ToString(CultureInfo.InvariantCulture) + ".txt";

    private static string Lines(string name, int count) =>
        string.Join('\n', Enumerable.Range(1, count).Select(n => string.Create(CultureInfo.InvariantCulture, $"{name} line {n} with some text to fill it")));

    private static IReadOnlyList<ModelEvent> Call(string tool, string arguments) =>
        ModelScript.Call(("r" + Interlocked.Increment(ref _calls).ToString(CultureInfo.InvariantCulture), tool, arguments));
}
