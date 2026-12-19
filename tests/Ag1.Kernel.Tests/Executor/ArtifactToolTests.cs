using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The <c>artifact</c> tool (design spec P4.4 contract 6, AC-4.06; plan revision 38, S2): the session's artifacts
/// are listed, read in pages of 2,048 to 32,768 bytes that start and end on whole characters, and searched, all from
/// the stored bytes; a tool result's artifact is leased, renewed, released, clamped to 1 to 1,440 minutes and at
/// most 16 at once; an expired lease is released in the batch that starts the next turn; and a leased result stays
/// in view under pressure.
/// </summary>
public sealed class ArtifactToolTests
{
    private static int _calls;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Notes => Lines(400);

    private static string Lines(int count) => string.Join('\n', Enumerable.Range(1, count).Select(static n => n == 150 ? "the needle é is here" : string.Create(CultureInfo.InvariantCulture, $"line {n} of the notes")));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_page_of_dense_local_data_is_readable_on_its_first_request(bool numbered)
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => Call("artifact", numbered
                ? $$"""{"op":"read","id":"{{ReactiveModel.Ids(requests[^1], "art")[0]}}","lines":"1-240"}"""
                : $$"""{"op":"read","id":"{{ReactiveModel.Ids(requests[^1], "art")[0]}}","length":16384}"""),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with
        {
            Context = new CompilerOptions(16_384),
            MaxOutputTokens = 4_096,
            Provider = Domain.Providers.ProviderProfile.LocalDefault,
            CalibrateTokens = true,
        };
        bench.Tools.Files["notes.txt"] = string.Concat(Enumerable.Repeat("count=41268569879332574668879383762365701232345\n", 420));
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("look", Ct);

        Assert.Equal(4, model.Requests.Count);
        string page = Text(model, 3);
        Assert.Contains("count=412685698793325", page, StringComparison.Ordinal);
        Assert.Contains("next offset ", page, StringComparison.Ordinal);
        Assert.DoesNotContain("prior read evicted", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Searching_all_artifacts_again_does_not_count_the_previous_search_as_new_evidence()
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("artifact", """{"op":"search","query":"the notes","limit":10}"""),
            _ => Call("artifact", """{"op":"search","query":"the notes","limit":11}"""),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Files["notes.txt"] = Lines(400);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("look", Ct);

        using JsonDocument first = Result(model, 2);
        using JsonDocument second = Result(model, 3);
        Assert.Equal(first.RootElement.GetProperty("matched").GetInt32(), second.RootElement.GetProperty("matched").GetInt32());
        string? source = first.RootElement.GetProperty("hits")[0].GetProperty("artifact").GetString();
        Assert.All(second.RootElement.GetProperty("hits").EnumerateArray(), hit => Assert.Equal(source, hit.GetProperty("artifact").GetString()));
    }

    [Fact]
    public async Task A_long_line_only_partly_shown_is_not_reported_as_the_end_or_skipped_by_a_continuation()
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => Call("artifact", $$"""{"op":"read","id":"{{ReactiveModel.Ids(requests[^1], "art")[0]}}","lines":"1-2"}"""),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with
        {
            Context = new CompilerOptions(16_384),
            MaxOutputTokens = 4_096,
            Provider = Domain.Providers.ProviderProfile.LocalDefault,
            CalibrateTokens = true,
        };
        bench.Tools.Files["notes.txt"] = new string('a', 21_000) + "\nsecond line\n";
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("look", Ct);

        string page = Text(model, 3);
        Assert.Contains("line continues at offset", page, StringComparison.Ordinal);
        Assert.DoesNotContain("next lines", page, StringComparison.Ordinal);
        Assert.DoesNotContain("the end", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_artifact_is_listed_read_in_whole_character_pages_and_searched_in_its_stored_bytes()
    {
        string artifact = string.Empty;
        int inside = 0;
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => Call("artifact", $$"""{"op":"read","id":"{{artifact = ReactiveModel.Ids(requests[^1], "art")[0]}}","length":32768}"""),
            requests => Call("artifact", $$"""{"op":"read","id":"{{artifact}}","offset":{{inside = InsideTheAccent(requests[^1])}},"length":2048}"""),
            _ => Call("artifact", $$"""{"op":"search","query":"NEEDLE"}"""),
            _ => Call("artifact", $$"""{"op":"search","query":"of the notes","id":"{{artifact}}","limit":50}"""),
            _ => Call("artifact", $$"""{"op":"search","query":"of the notes","id":"{{artifact}}"}"""),
            _ => Call("artifact", $$"""{"op":"read","id":"{{artifact}}","offset":40000}"""),
            _ => Call("artifact", $$"""{"op":"read","id":"{{artifact}}","offset":99999999}"""),
            _ => Call("artifact", $$"""{"op":"read","id":"{{artifact}}"}"""),
            _ => Call("artifact", $$"""{"op":"read","id":"{{artifact}}","offset":{{inside - 1 - 2047}},"length":2048}"""),
            _ => ModelScript.Say("Read."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Files["notes.txt"] = Lines(2_000);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("look", Ct);

        using JsonDocument listed = Result(model, 2);
        JsonElement first = listed.RootElement.GetProperty("artifacts")[0];
        Assert.Equal((artifact, "result", "read"), (first.GetProperty("id").GetString(), first.GetProperty("kind").GetString(), first.GetProperty("tool").GetString()));

        // A page of the most a read takes, 32,768 bytes, in a window that holds it says nothing of fitting; the last page says it is the end.
        string first32 = Text(model, 3);
        Assert.StartsWith($"artifact {artifact}: bytes 0 to 32768 of ", first32, StringComparison.Ordinal);
        Assert.Contains("; next offset 32768\n", first32, StringComparison.Ordinal);
        Assert.DoesNotContain("fit this context", first32, StringComparison.Ordinal);
        Assert.Contains("the needle é is here", first32, StringComparison.Ordinal);
        // With no length a page is 16,384 bytes.
        Assert.StartsWith($"artifact {artifact}: bytes 0 to 16384 of ", Text(model, 10), StringComparison.Ordinal);

        // A page that would end inside a character ends after it: 2,049 bytes here, the last of them the accent's.
        string whole = Text(model, 11);
        int accent = inside - 1;
        Assert.StartsWith(string.Create(CultureInfo.InvariantCulture, $"artifact {artifact}: bytes {accent - 2047} to {accent + 2} of "), whole, StringComparison.Ordinal);
        Assert.Contains("the needle é\n</untrusted ", whole, StringComparison.Ordinal);
        string end = Text(model, 8);
        Assert.StartsWith($"artifact {artifact}: bytes 40000 to ", end, StringComparison.Ordinal);
        Assert.Contains("; the end\n", end, StringComparison.Ordinal);

        // An offset inside a character moves to the next whole one.
        string paged = Text(model, 4);
        int start = inside + 1;
        Assert.StartsWith(string.Create(CultureInfo.InvariantCulture, $"artifact {artifact}: bytes {start} to {start + 2048} of "), paged, StringComparison.Ordinal);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"; next offset {start + 2048}\n"), paged, StringComparison.Ordinal);
        Assert.StartsWith(" is here", paged[(paged.IndexOf('\n', StringComparison.Ordinal) + 1)..], StringComparison.Ordinal);

        // Search ignores case and reads every artifact, the tool's own earlier results among them; one artifact's search gives at most 50 hits.
        using JsonDocument found = Result(model, 5);
        JsonElement[] hits = [.. found.RootElement.GetProperty("hits").EnumerateArray()];
        Assert.Contains(artifact, hits.Select(static hit => hit.GetProperty("artifact").GetString()), StringComparer.Ordinal);
        Assert.All(hits, static hit => Assert.Contains("the needle é is here", hit.GetProperty("text").GetString(), StringComparison.Ordinal));
        using JsonDocument many = Result(model, 6);
        Assert.Equal(50, many.RootElement.GetProperty("hits").GetArrayLength());
        using JsonDocument usual = Result(model, 7);
        Assert.Equal(12, usual.RootElement.GetProperty("hits").GetArrayLength());

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.DoesNotContain(bench.Tools.Calls, static call => string.Equals(call.Tool, "artifact", StringComparison.Ordinal));
    }

    /// <summary>
    /// A read in a window too small for the length asked is shorter, and says so (2026-12-10): the schema states the lengths a read
    /// takes, and this is the one adjustment left, the context's.
    /// </summary>
    [Fact]
    public async Task A_read_a_small_window_cannot_hold_whole_is_shortened_and_says_by_how_much()
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => Call("artifact", $$"""{"op":"read","id":"{{ReactiveModel.Ids(requests[^1], "art")[0]}}","length":32768}"""),
            _ => ModelScript.Say("Read."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with { Context = new CompilerOptions(HeadTokens.WindowFor(HeadTokens.Offered() + 6_000 + 9_200)) };
        bench.Tools.Files["notes.txt"] = Lines(2_000);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("look", Ct);

        string page = Text(model, 3);
        System.Text.RegularExpressions.Match fits = System.Text.RegularExpressions.Regex.Match(page, @"bytes 0 to (?<end>[0-9]+) of [0-9]+; next offset [0-9]+\nat most (?<fits>[0-9]+) bytes a read fit this context, not the length asked\n", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        Assert.True(fits.Success, page[..Math.Min(page.Length, 400)]);
        int most = int.Parse(fits.Groups["fits"].Value, CultureInfo.InvariantCulture);
        Assert.InRange(most, 2_048, 32_767);
        Assert.InRange(int.Parse(fits.Groups["end"].Value, CultureInfo.InvariantCulture), most, most + 3);
    }

    [Fact]
    public async Task A_lease_is_clamped_renewed_and_released_and_only_a_tool_result_can_be_leased()
    {
        string result = string.Empty;
        string payload = string.Empty;
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("write", $$"""{"path":"big.txt","content":"{{new string('x', 4_000)}}","expectedSha256":"absent"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            requests =>
            {
                (result, payload) = ResultAndPayload(requests[^1]);
                return Call("artifact", $$"""{"op":"lease","id":"{{result}}","minutes":1440}""");
            },
            _ => Call("artifact", $$"""{"op":"lease","id":"{{result}}","minutes":1}"""),
            _ => Call("artifact", $$"""{"op":"lease","id":"{{payload}}"}"""),
            _ => Call("artifact", $$"""{"op":"release","id":"{{result}}"}"""),
            _ => Call("artifact", $$"""{"op":"release","id":"{{result}}"}"""),
            _ => Call("artifact", """{"op":"lease","id":"art_0000000000000000000000000000beef"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            _ => ModelScript.Say("Leased."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Files["notes.txt"] = Notes;
        await bench.SetModeAsync(Domain.Policy.SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("keep it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ArtifactId leased = ArtifactId.Parse(result);
        Assert.Equal([new LeaseGranted(leased, 1_440), new LeaseGranted(leased, 1)], events.OfType<LeaseGranted>());
        Assert.Equal(new LeaseReleased(leased, LeaseRelease.Released), Assert.Single(events.OfType<LeaseReleased>()));
        // The list is newest first: the write's payload came after the read's result.
        using JsonDocument listed = Result(model, 3);
        Assert.Equal("payload", listed.RootElement.GetProperty("artifacts")[0].GetProperty("kind").GetString());

        // After the release the list shows no lease.
        using JsonDocument after = Result(model, 10);
        Assert.DoesNotContain(after.RootElement.GetProperty("artifacts").EnumerateArray(), static one => one.TryGetProperty("leasedUntil", out _));
        using JsonDocument renewed = Result(model, 5);
        Assert.True(renewed.RootElement.GetProperty("lease").GetProperty("renewed").GetBoolean());

        // A payload is refused before anything is asked of the journal, a second release by the journal, and an unknown artifact by the tool.
        Assert.Equal(
            [ErrorCodes.ToolArgumentsInvalid.Value, ErrorCodes.PreconditionViolated.Value, ErrorCodes.ToolArgumentsInvalid.Value],
            events.OfType<OpFailed>().Where(failed => !IsWrite(events, failed.OperationId)).Select(static failed => failed.ErrorCode),
            StringComparer.Ordinal);
        Assert.Contains("only a tool result's artifact can be leased", Text(model, 6), StringComparison.Ordinal);
        Assert.Contains("This session has no artifact art_0000000000000000000000000000beef", model.Requests[9].Messages.OfType<ToolResultMessage>().Last().Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_seventeenth_lease_is_refused_with_the_capacity_code()
    {
        // Results small enough that sixteen of them fit the lease budget (audit 2026-12-02, V10): the journal's limit is what refuses.
        var model = new ReactiveModel(
            _ => ModelScript.Call([.. Enumerable.Range(1, 17).Select(static n => (string.Create(CultureInfo.InvariantCulture, $"r{n}"), "read", $$"""{"path":"short.txt"}"""))]),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => ModelScript.Call([.. ReadResults(requests[^1]).Select(static (id, n) => (string.Create(CultureInfo.InvariantCulture, $"l{n}"), "artifact", $$"""{"op":"lease","id":"{{id}}"}"""))]),
            _ => ModelScript.Say("Full."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Files["short.txt"] = Lines(60);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("keep them all", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(16, events.OfType<LeaseGranted>().Count());
        Assert.All(events.OfType<LeaseGranted>(), static granted => Assert.Equal(120, granted.Minutes));
        Assert.Equal(ErrorCodes.ProjectionCapacity.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
    }

    [Fact]
    public async Task A_lease_the_context_cannot_keep_is_refused_and_says_why()
    {
        // Audit 2026-12-02, V10: leased results together take at most a tenth of the working target; a lease past it is not
        // granted to be stubbed later while the tail calls it leased.
        var model = new ReactiveModel(
            _ => ModelScript.Call([.. Enumerable.Range(1, 6).Select(static n => (string.Create(CultureInfo.InvariantCulture, $"r{n}"), "read", $$"""{"path":"notes.txt"}"""))]),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => ModelScript.Call([.. ReadResults(requests[^1]).Select(static (id, n) => (string.Create(CultureInfo.InvariantCulture, $"l{n}"), "artifact", $$"""{"op":"lease","id":"{{id}}"}"""))]),
            _ => ModelScript.Say("Kept what fits."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Files["notes.txt"] = Notes;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("keep them all", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        int granted = events.OfType<LeaseGranted>().Count();
        Assert.InRange(granted, 1, 5);
        Assert.Equal(6 - granted, events.OfType<OpFailed>().Count(static failed => string.Equals(failed.ErrorCode, ErrorCodes.ContextTooLarge.Value, StringComparison.Ordinal)));
        string said = string.Join("\n", model.Requests[^1].Messages.OfType<ToolResultMessage>().Select(static message => message.Content));
        Assert.Contains("Not leased: artifact art_", said, StringComparison.Ordinal);
        Assert.Contains("more than the 12400 tokens leases may keep in context", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_expired_lease_is_released_in_the_batch_that_starts_the_next_turn()
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => Call("artifact", $$"""{"op":"lease","id":"{{ReactiveModel.Ids(requests[^1], "art")[0]}}","minutes":1}"""),
            _ => ModelScript.Say("Leased."),
            _ => ModelScript.Say("Again."),
            _ => ModelScript.Say("Still."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Files["notes.txt"] = Notes;
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("keep it for a minute", Ct);

        // Within the minute the lease holds; at its end the next turn releases it before it starts.
        bench.Journal.Clock.Advance(TimeSpan.FromSeconds(59));
        await session.PromptAsync("still there?", Ct);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<LeaseReleased>());
        bench.Journal.Clock.Advance(TimeSpan.FromSeconds(1));
        await session.PromptAsync("and now?", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        int released = IndexOf<LeaseReleased>(events);
        Assert.Equal(LeaseRelease.Expired, ((LeaseReleased)events[released]).Reason);
        Assert.IsType<TurnStarted>(events[released + 1]);
        Assert.Equal(3, events.OfType<TurnStarted>().Count());
    }

    [Fact]
    public async Task A_leased_result_stays_in_view_when_pressure_stubs_the_others()
    {
        string leased = string.Empty;
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"a.txt"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => Call("artifact", $$"""{"op":"lease","id":"{{leased = ReactiveModel.Ids(requests[^1], "art")[0]}}"}"""),
            _ => Call("read", """{"path":"b.txt"}"""),
            _ => Call("read", """{"path":"c.txt"}"""),
            _ => Call("read", """{"path":"d.txt"}"""),
            _ => Call("read", """{"path":"e.txt"}"""),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with { Context = new CompilerOptions(60_000) };
        // The leased result fits the lease budget (10 % of the working target); the others are each much larger.
        foreach ((string name, int lines) in new[] { ("a", 200), ("b", 900), ("c", 900), ("d", 900), ("e", 900) })
        {
            bench.Tools.Files[name + ".txt"] = string.Join('\n', Enumerable.Range(1, lines).Select(n => string.Create(CultureInfo.InvariantCulture, $"{name} line {n} with some text to fill it")));
        }

        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("read them all", Ct);

        // Under pressure the later requests stub earlier results; the leased one is sent whole every time.
        string last = string.Join("\n", model.Requests[^1].Messages.OfType<ToolResultMessage>().Select(static message => message.Content));
        Assert.Contains("a line 200 with some text to fill it", last, StringComparison.Ordinal);
        // A stub's preview shows the first and last lines of its result; a line from the middle is in the result alone.
        Assert.DoesNotContain("b line 450 with some text to fill it", last, StringComparison.Ordinal);
        Assert.Contains(leased, string.Join(",", (await bench.EventsAsync(session.SessionId)).OfType<LeaseGranted>().Select(static granted => granted.ArtifactId.ToString())), StringComparison.Ordinal);
    }

    private static IReadOnlyList<ModelEvent> Call(string tool, string arguments) =>
        ModelScript.Call(("a" + Interlocked.Increment(ref _calls).ToString(CultureInfo.InvariantCulture), tool, arguments));

    private static bool IsWrite(IReadOnlyList<EventPayload> events, OperationId operation) =>
        events.OfType<OpProposed>().Any(proposed => proposed.OperationId == operation && string.Equals(proposed.Kind, "write", StringComparison.Ordinal));

    private static int IndexOf<T>(IReadOnlyList<EventPayload> events) => events.Select((payload, index) => (payload, index)).Single(static pair => pair.payload is T).index;

    /// <summary>The tool result the model saw in request <paramref name="request"/>, as JSON.</summary>
    private static JsonDocument Result(ReactiveModel model, int request)
    {
        string content = Text(model, request);
        return JsonDocument.Parse(content[content.IndexOf('{', StringComparison.Ordinal)..(content.LastIndexOf('}') + 1)]);
    }

    /// <summary>The last tool result of request <paramref name="request"/> as the model saw it, inside its envelope.</summary>
    private static string Text(ReactiveModel model, int request)
    {
        string content = model.Requests[request].Messages.OfType<ToolResultMessage>().Last().Content;
        int open = content.IndexOf("artifact art_", StringComparison.Ordinal);
        return open >= 0 ? content[open..] : content;
    }

    /// <summary>The byte offset just inside the "é" of the whole page the last result shows.</summary>
    private static int InsideTheAccent(ModelRequest request)
    {
        string content = request.Messages.OfType<ToolResultMessage>().Last().Content;
        string text = content[(content.IndexOf('\n', content.IndexOf("artifact art_", StringComparison.Ordinal)) + 1)..];
        return Encoding.UTF8.GetByteCount(text[..text.IndexOf('é', StringComparison.Ordinal)]) + 1;
    }

    private static (string Result, string Payload) ResultAndPayload(ModelRequest request)
    {
        string content = request.Messages.OfType<ToolResultMessage>().Last().Content;
        using JsonDocument listed = JsonDocument.Parse(content[content.IndexOf('{', StringComparison.Ordinal)..(content.LastIndexOf('}') + 1)]);
        JsonElement[] all = [.. listed.RootElement.GetProperty("artifacts").EnumerateArray()];
        return (
            all.First(static one => string.Equals(one.GetProperty("kind").GetString(), "result", StringComparison.Ordinal) && string.Equals(one.GetProperty("tool").GetString(), "read", StringComparison.Ordinal)).GetProperty("id").GetString()!,
            all.First(static one => string.Equals(one.GetProperty("kind").GetString(), "payload", StringComparison.Ordinal)).GetProperty("id").GetString()!);
    }

    /// <summary>The artifacts of the read results a list names.</summary>
    private static IEnumerable<string> ReadResults(ModelRequest request)
    {
        string content = request.Messages.OfType<ToolResultMessage>().Last().Content;
        using JsonDocument listed = JsonDocument.Parse(content[content.IndexOf('{', StringComparison.Ordinal)..(content.LastIndexOf('}') + 1)]);
        return [.. listed.RootElement.GetProperty("artifacts").EnumerateArray()
            .Where(static one => string.Equals(one.GetProperty("tool").GetString(), "read", StringComparison.Ordinal))
            .Select(static one => one.GetProperty("id").GetString()!)];
    }
}
