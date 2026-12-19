using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Replay;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Design spec §7.12.5 CV-8, AC-4.29 to AC-4.32: what a model was sent is the stored bytes, on any build.
/// A session is run by this build; then a later build reads its journal — a build whose renderers were changed
/// on purpose: tool results in another format and cut shorter, another envelope layout, another stub wording,
/// no salient lines, other markers, another tail. Every request the first build made is put together again
/// byte for byte; the session goes on with its history unchanged; every artifact reads as the text that was
/// placed in context; every stub is the stub that was sent; and every digest is the digest of stored bytes.
/// </summary>
public sealed class CrossBuildTests
{
    // The window is sized so that the worked session is under pressure and a later build still finds results to stub
    // that the earlier one left whole: 16,000 with the head of the seven tools of P3, which this test offers whatever
    // later steps add (SurfaceCatalog); outside the band the later build finds none, and the test would claim nothing.
    // 16,000 until the system prompt gained its working-state section (audit of 2026-12-02, G8) and the tools' descriptions
    // grew (T6 to T12), when it was 18,000 for a head of 4,125 estimated tokens; the head was tightened to 2,907 on 2026-12-03,
    // and the window follows it so that the session is under the same pressure as before (62 % of it less the head, about 7,000).
    // 16,500 since a server on the owner's machine is sent every harness state where it stood (the prompt-cache finding of
    // 2026-12-11): the states of a request take part of the window, and 16,000 left no stub of the first turn in view. Every test
    // of the class passed at 16,500 and 16,750, not at 16,250 or 17,000. 16,000 again once the fixed cost counts the live state as
    // what changed, as that wire sends it, not whole (2026-12-11): every test of the class passes at 16,000 and 16,250, not at 16,500
    // or 16,750, where the session is under too little pressure for the later build to reduce a result.
    private const int Window = 16_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Scenarios => [.. ReplayScenarios.All.Select(static scenario => scenario.Name)];

    [Fact]
    public async Task Every_request_of_a_session_is_put_together_again_byte_for_byte_by_a_build_with_other_renderers()
    {
        await using KernelBench bench = await WorkedAsync();
        SessionId id = await RunAsync(bench);
        IReadOnlyList<ModelRequest> sent = bench.Model.Requests;

        await bench.CrashAndRestartAsync();
        bench.BecomeALaterBuild();
        IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, id, Ct);

        Assert.Equal(sent.Count, replayed.Count);
        Assert.All(Enumerable.Range(0, sent.Count), at => Assert.Empty(RequestBytes.Differences(sent[at], replayed[at].Request!)));
        Assert.All(Enumerable.Range(0, sent.Count), at => Assert.Equal(ModelCodec.RequestDigest(sent[at]), replayed[at].Digest));

        // The session was a hard one: every rung up to pruning, both kinds of artifact, and a marker.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(id);
        Rung[] rungs = [.. events.OfType<ContextReduced>().SelectMany(static reduced => reduced.Entries).Select(static entry => entry.Rung).Distinct()];
        Assert.Contains(Rung.ResultStub, rungs);
        Assert.Contains(Rung.PayloadStub, rungs);
        Assert.Contains(Rung.MetadataEvicted, rungs);
        Assert.Contains(Rung.RoundPruned, rungs);
        Assert.Contains(events.OfType<ContextCompiled>(), static compiled => compiled.Parts!.Markers.Count > 0);
        Assert.Contains(events.OfType<ArtifactRecorded>(), static artifact => artifact.Kind == ArtifactKind.Payload);
    }

    [Fact]
    public async Task A_later_build_goes_on_with_the_history_the_earlier_build_sent_and_words_only_what_is_new()
    {
        await using KernelBench bench = await WorkedAsync();
        SessionId id = await RunAsync(bench);
        ModelRequest last = bench.Model.Requests[^1];
        int before = (await bench.EventsAsync(id)).Count;

        await bench.CrashAndRestartAsync();
        bench.BecomeALaterBuild();
        bench.Answer(ModelScript.Call(("n1", "read", """{"path":"f20.txt"}""")), ModelScript.Call(("n2", "grep", """{"pattern":"n2"}""")), ModelScript.Say("Three."));
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("third", Ct);

        // The first request of the later build: the earlier history, unchanged, then what was not sent before.
        IReadOnlyList<ModelRequest> later = bench.Model.Requests;
        EventPayload[] after = [.. (await bench.EventsAsync(id)).Skip(before)];
        Assert.False(after.OfType<ContextCompiled>().First().Compile!.Rebase);
        Assert.DoesNotContain(after.OfType<ContextRebased>(), static rebased => rebased.Key is not null);
        Assert.All(Enumerable.Range(0, last.Messages.Count - 1), at => Assert.True(RequestPrefix.SameBytes(last.Messages[at], later[0].Messages[at]), $"message {at + 1} of the history changed under the later build"));
        Assert.Equal(last.Messages.Count + 3, later[0].Messages.Count);

        // The later build is at work: what it words for the first time carries its sign; nothing older does.
        Assert.Contains(MutatedRenderer.Sign, later[0].Tail(), StringComparison.Ordinal);
        Assert.Contains(later[^1].ToolResults(), static result => result.Content.Contains(MutatedCatalog.Sign, StringComparison.Ordinal));
        Assert.All(later[0].Messages.Take(last.Messages.Count - 1).Select(Text), static text => Assert.DoesNotContain(MutatedRenderer.Sign, text, StringComparison.Ordinal));

        // And both builds' requests are put together again from the journal.
        IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, id, Ct);
        Assert.All(Enumerable.Range(0, later.Count), at => Assert.Empty(RequestBytes.Differences(later[at], replayed[replayed.Count - later.Count + at].Request!)));
        Assert.True(bench.Journal.Verify().IsValid, bench.Journal.Verify().Detail);
    }

    [Fact]
    public async Task Every_artifact_reads_as_the_text_that_was_placed_in_context_whatever_build_reads_it()
    {
        await using KernelBench bench = await WorkedAsync();
        SessionId id = await RunAsync(bench);
        IReadOnlyList<ModelRequest> sent = bench.Model.Requests;
        ArtifactRecorded[] artifacts = [.. (await bench.EventsAsync(id)).OfType<ArtifactRecorded>()];
        ArtifactRecorded output = await OutputArtifactAsync(bench, id);

        await bench.CrashAndRestartAsync();
        bench.BecomeALaterBuild();

        ToolResultMessage[] results = [.. sent.SelectMany(static request => request.ToolResults())];
        ToolCallBlock[] calls = [.. sent.SelectMany(static request => request.Messages.OfType<AssistantMessage>()).SelectMany(static message => message.Blocks.OfType<ToolCallBlock>())];
        Assert.Contains(artifacts, static artifact => artifact.Kind == ArtifactKind.Result);
        Assert.Contains(artifacts, static artifact => artifact.Kind == ArtifactKind.Payload);
        foreach (ArtifactRecorded artifact in artifacts)
        {
            string text = Encoding.UTF8.GetString(await ArtifactContent.ReadAsync(bench.Writer.Blobs, artifact, Ct));
            if (Archive.Is(artifact))
            {
                // An archive of what left the view (audit 2026-12-02, X4): stored bytes too, read as they were recorded.
                Assert.StartsWith(Archive.Header + "\n", text, StringComparison.Ordinal);
            }
            else if (artifact.Kind == ArtifactKind.Result)
            {
                // The result as the model was first shown it: the envelope names the digest and size of exactly this text.
                ToolResultMessage shown = results.First(result => result.Content.StartsWith("<untrusted source=\"tool:", StringComparison.Ordinal) && result.Content.Contains($"op=\"{artifact.OperationId}\"", StringComparison.Ordinal));
                Assert.Contains($" content-sha256=\"{Convert.ToHexStringLower(artifact.Sha256.ToArray())}\" bytes=\"{artifact.Bytes}\" ", shown.Content, StringComparison.Ordinal);
                Assert.Contains(text, shown.Content, StringComparison.Ordinal);
            }
            else
            {
                // The arguments as the model was sent them, before a reference took their place.
                ToolCallBlock shown = calls.First(call => string.Equals(call.Id, artifact.Selector, StringComparison.Ordinal) && call.Arguments.TryGetProperty("content", out _));
                Assert.Equal(shown.Arguments.GetRawText(), text);
            }

            Assert.Equal((artifact.Bytes, artifact.Sha256), (Encoding.UTF8.GetByteCount(text), Sha256Digest.Compute(Encoding.UTF8.GetBytes(text))));
        }

        // An output stream is its stored bytes as well.
        Assert.Equal("the whole output of a command\n"u8.ToArray(), await ArtifactContent.ReadAsync(bench.Writer.Blobs, output, Ct));
    }

    [Fact]
    public async Task A_stub_with_its_salient_lines_is_the_stub_that_was_sent_and_a_new_stub_names_the_stored_text()
    {
        await using KernelBench bench = await WorkedAsync();
        SessionId id = await RunAsync(bench, turns: 1);
        ModelRequest last = bench.Model.Requests[^1];
        ToolResultMessage[] stubs = [.. last.ToolResults().Where(static result => result.Content.Contains(StubText.Header, StringComparison.Ordinal))];
        ArtifactRecorded[] artifacts = [.. (await bench.EventsAsync(id)).OfType<ArtifactRecorded>()];
        Assert.Contains(stubs, static stub => stub.Content.Contains("\nsalient:\n", StringComparison.Ordinal));

        await bench.CrashAndRestartAsync();
        bench.BecomeALaterBuild();
        // Keep reading through a second reduction. Four reads can still fit after the previous pass reached low water.
        bench.Answer([.. Enumerable.Range(30, 10).Select(static file => ModelScript.Call(($"n{file}", "read", $$"""{"path":"f{{file}}.txt"}"""))), ModelScript.Say("More.")]);
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("more", Ct);

        // Every stub the earlier build sent that is still in view is the same bytes, salient lines and all.
        IReadOnlyList<ModelRequest> later = bench.Model.Requests;
        foreach (ToolResultMessage stub in stubs)
        {
            ToolResultMessage[] now = [.. later.SelectMany(static request => request.ToolResults()).Where(result => string.Equals(result.ToolCallId, stub.ToolCallId, StringComparison.Ordinal) && result.Content.Contains("artifact: art_", StringComparison.Ordinal) && !result.Content.Contains("evicted", StringComparison.Ordinal))];
            Assert.All(now, result => Assert.True(RequestPrefix.SameBytes(stub, result), $"the stub of call {stub.ToolCallId} was worded again"));
        }

        Assert.True(RequestPrefix.SameBytes(stubs[0], later[0].ToolResults().First(result => string.Equals(result.ToolCallId, stubs[0].ToolCallId, StringComparison.Ordinal))));

        // The later build reduces results the earlier build wrote. The new form is in the later build's words, and it names the artifact and
        // the size of the stored text, not of anything rendered now. (R4 now takes the newest stubs first, audit 2026-12-02, X5, so what the
        // later build stubs it also evicts at once to stay within the stub budget: its new forms are evicted lines; this test looked for
        // stubs while the oldest went first.)
        ToolResultMessage[] fresh = [.. later.SelectMany(static request => request.ToolResults()).Where(static result => result.Content.Contains($"[evicted {MutatedRenderer.Sign}", StringComparison.Ordinal) || result.Content.Contains($"[stored elsewhere {MutatedRenderer.Sign}]", StringComparison.Ordinal))];
        Assert.NotEmpty(fresh);
        Assert.All(fresh, static stub => Assert.DoesNotContain("\nsalient:\n", stub.Content, StringComparison.Ordinal));
        Assert.Contains(fresh, stub => artifacts.Any(artifact => stub.Content.Contains($"artifact: {artifact.ArtifactId}\n", StringComparison.Ordinal)
            && (stub.Content.Contains(string.Create(CultureInfo.InvariantCulture, $": 1 artifact, {artifact.Bytes} bytes."), StringComparison.Ordinal)
                || (stub.Content.Contains(string.Create(CultureInfo.InvariantCulture, $"size: {artifact.Bytes} bytes\n"), StringComparison.Ordinal)
                    && stub.Content.Contains($"sha256: {Convert.ToHexStringLower(artifact.Sha256.ToArray())}\n", StringComparison.Ordinal)))));
    }

    [Fact]
    public async Task Every_digest_of_what_a_model_was_sent_is_the_digest_of_stored_bytes_and_stays_what_it_was()
    {
        await using KernelBench bench = await WorkedAsync();
        SessionId id = await RunAsync(bench);
        IReadOnlyList<(string Type, Sha256Digest Payload)> journal = await bench.FingerprintAsync();

        await bench.CrashAndRestartAsync();
        bench.BecomeALaterBuild();
        bench.Answer(ModelScript.Call(("n1", "read", """{"path":"f20.txt"}""")), ModelScript.Say("Three."));
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("third", Ct);

        // Nothing the earlier build journaled was touched; the later build only added to it.
        IReadOnlyList<(string Type, Sha256Digest Payload)> now = await bench.FingerprintAsync();
        Assert.Equal(journal, now.Take(journal.Count));

        // Every digest the journal holds for context is the digest of a stored blob: the blob store hashes what it reads.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(id);
        Sha256Digest[] named =
        [
            .. events.OfType<ContextRecorded>().SelectMany(static recorded => recorded.Messages).Select(static message => message.Digest),
            .. events.OfType<ContextReduced>().SelectMany(static reduced => reduced.Entries).Where(static entry => entry.StubDigest is not null).Select(static entry => entry.StubDigest!.Value),
            .. events.OfType<ContextCompiled>().SelectMany(static compiled => new[] { compiled.Parts!.System, compiled.Parts.Tools, compiled.Parts.Tail }.Concat(compiled.Parts.Markers.Select(static marker => marker.Digest))),
            .. events.OfType<ArtifactRecorded>().Select(static artifact => artifact.Sha256),
        ];
        Assert.True(named.Length > 100);
        foreach (Sha256Digest digest in named.Distinct())
        {
            Assert.Equal(digest, Sha256Digest.Compute(await ReceiptStore.ReadAsync(bench.Writer.Blobs, digest, Ct)));
        }

        // And every request digest is the digest of the request those stored bytes make.
        IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, id, Ct);
        Assert.Equal(events.OfType<TurnModelRequested>().Select(static requested => requested.RequestDigest), replayed.Select(static request => ModelCodec.RequestDigest(request.Request!)));
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task Each_recorded_transcript_replays_to_the_same_model_inputs_under_a_build_with_other_renderers(string name)
    {
        ReplayScenario scenario = ReplayScenarios.Named(name);
        await using KernelBench bench = await KernelBench.CreateAsync([.. scenario.Responses]);
        foreach ((string path, string content) in scenario.Files)
        {
            bench.Tools.Files[path] = content;
        }

        foreach (bool approve in scenario.Approvals)
        {
            _ = approve ? bench.Presenter.Approve() : bench.Presenter.Deny();
        }

        await bench.SetModeAsync(scenario.Mode);
        SessionActor session = await bench.StartSessionAsync();
        foreach (string prompt in scenario.Prompts)
        {
            await session.PromptAsync(prompt, Ct);
        }

        IReadOnlyList<ModelRequest> sent = bench.Model.Requests;
        await bench.CrashAndRestartAsync();
        bench.BecomeALaterBuild();
        IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, session.SessionId, Ct);
        bench.Answer(ModelScript.Say("And on."));
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("go on", Ct);

        Assert.Equal(sent.Count, replayed.Count);
        Assert.All(Enumerable.Range(0, sent.Count), at => Assert.Empty(RequestBytes.Differences(sent[at], replayed[at].Request!)));
        ModelRequest next = bench.Model.Requests[0];
        Assert.All(Enumerable.Range(0, sent[^1].Messages.Count - 1), at => Assert.True(RequestPrefix.SameBytes(sent[^1].Messages[at], next.Messages[at]), $"message {at + 1} of the history changed under the later build"));
    }

    /// <summary>A bench in a small window whose model works through two turns of searches, reads and one large write.</summary>
    internal static async Task<KernelBench> WorkedAsync()
    {
        string content = string.Concat(Enumerable.Range(0, 120).Select(static line => string.Create(CultureInfo.InvariantCulture, $"line {line}: text that is written to the file\n")));
        string write = $$"""{"path":"out.txt","content":"{{content.Replace("\n", "\\n", StringComparison.Ordinal)}}","expectedSha256":"absent"}""";
        IReadOnlyList<ModelEvent>[] script =
        [
            .. Enumerable.Range(1, 6).SelectMany(static round => new[] { ModelScript.Call(($"g{round}", "grep", $$"""{"pattern":"g{{round}}"}""")), ModelScript.Call(($"c{round}", "read", $$"""{"path":"f{{round}}.txt"}""")) }),
            ModelScript.Say("One."),
            ModelScript.Call(("w1", "write", write)),
            .. Enumerable.Range(7, 8).Select(static round => ModelScript.Call(($"c{round}", "read", $$"""{"path":"f{{round}}.txt"}"""))),
            ModelScript.Say("Two."),
        ];
        KernelBench bench = await KernelBench.CreateAsync(script);
        bench.Options = bench.Options with { Context = new CompilerOptions(Window) };
        bench.Catalog = SurfaceCatalog.OfP3();
        for (int file = 1; file <= 40; file++)
        {
            bench.Tools.Files[string.Create(CultureInfo.InvariantCulture, $"f{file}.txt")] =
                string.Concat(Enumerable.Range(0, 40).Select(line => string.Create(CultureInfo.InvariantCulture, $"file {file} line {line}: text of an ordinary length, read by a tool\n")));
        }

        // A search that finds lines a stub will keep as salient.
        bench.Tools.On("grep", static call =>
        {
            string pattern = call.Text("pattern")!;
            string matches = string.Join(',', Enumerable.Range(1, 24).Select(line => $$"""{"file":"src/{{pattern}}.cs","line":{{line}},"text":"error in {{pattern}} at step {{line}}: the value was not what the caller expected"}"""));
            return ValueTask.FromResult(ScriptedToolHost.Succeeded(call, $$"""{"matches":[{{matches}}],"filesSearched":12,"filesSkipped":0,"truncated":false}"""));
        });
        bench.Presenter.Approve();
        return bench;
    }

    /// <summary>Runs the first turn, or both, and returns the session.</summary>
    internal static async Task<SessionId> RunAsync(KernelBench bench, int turns = 2)
    {
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("search and read", Ct);
        if (turns > 1)
        {
            await session.PromptAsync("write it, then read on", Ct);
        }

        return session.SessionId;
    }

    /// <summary>Records an output artifact for the first settled operation of the session, as a later tool will.</summary>
    private static async Task<ArtifactRecorded> OutputArtifactAsync(KernelBench bench, SessionId id)
    {
        OperationId operation = (await bench.EventsAsync(id)).OfType<OpSucceeded>().First().OperationId;
        BlobReference stored = await ReceiptStore.StoreAsync(bench.Writer.Blobs, "the whole output of a command\n"u8.ToArray());
        var output = new ArtifactRecorded(ArtifactId.New(bench.Journal.Ids), ArtifactKind.Output, stored.Digest, stored.Size, "shell", operation, Selector: "output");
        await bench.AppendToSessionAsync(id, output);
        return output;
    }

    private static string Text(ModelMessage message) => message switch
    {
        UserMessage user => user.Text,
        ToolResultMessage result => result.Content,
        _ => string.Empty,
    };
}
