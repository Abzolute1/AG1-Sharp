using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Design spec AC-3.19, §7.12.1 (CV-1): the head and history of each request are the beginning of the next,
/// byte for byte; mode and taint appear only in the request-local tail; every request is compiled and recorded
/// before it is sent; and a session rebuilt from the journal continues with the same bytes.
/// </summary>
public sealed class PrefixTests
{
    private const string Shell = """{"command":"Get-ChildItem"}""";
    private const string Read = """{"path":"notes.txt"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_head_and_history_of_each_request_begin_the_next_across_turns()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", Read)),
            ModelScript.Call(("c2", "shell", Shell), ("c3", "read", """{"path":"missing.txt"}""")),
            ModelScript.Say("One."),
            ModelScript.Call(("c4", "read", Read)),
            ModelScript.Say("Two."));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("first", Ct);
        await session.PromptAsync("second", Ct);

        IReadOnlyList<ModelRequest> requests = bench.Model.Requests;
        Assert.Equal(5, requests.Count);
        Assert.Empty(RequestPrefix.Problems(requests));
        // Each answered request's tail stays where it was sent, before the answer (audit 2026-12-02, V1).
        Assert.Equal([2, 5, 9, 12, 15], requests.Select(static request => request.Messages.Count));
        Assert.All(requests, static request => Assert.StartsWith("<harness-state>", request.Tail(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Changing_the_mode_alters_only_the_tail()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("One."), ModelScript.Say("Two."));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("first", Ct);
        await bench.SetModeAsync(SessionMode.Autonomous);
        await session.PromptAsync("second", Ct);

        IReadOnlyList<ModelRequest> requests = bench.Model.Requests;
        Assert.Empty(RequestPrefix.Problems(requests));
        Assert.Contains("mode: interactive", requests[0].Tail(), StringComparison.Ordinal);
        Assert.Contains("mode: autonomous", requests[1].Tail(), StringComparison.Ordinal);
        Assert.Equal(["first", requests[0].Tail(), "One.", "second"], requests[1].Messages.Take(4).Select(Text), StringComparer.Ordinal);

        // The session took the new policy in when it admitted the second turn, before the turn started.
        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        int changed = Enumerable.Range(0, types.Count).Single(at => string.Equals(types[at], EventTypes.SessionPolicyChanged, StringComparison.Ordinal));
        Assert.Equal(EventTypes.TurnStarted, types[changed + 1]);
    }

    [Fact]
    public async Task Taint_alters_only_the_tail()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)), ModelScript.Say("Done."));
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        IReadOnlyList<ModelRequest> requests = bench.Model.Requests;
        Assert.Empty(RequestPrefix.Problems(requests));
        Assert.Contains("tainted: no", requests[0].Tail(), StringComparison.Ordinal);
        Assert.Contains("tainted: yes", requests[1].Tail(), StringComparison.Ordinal);
        Assert.All(requests[1].Messages.Where(static message => message is not TailMessage), static message => Assert.DoesNotContain("tainted:", Text(message), StringComparison.Ordinal));
        Assert.Equal(requests[0].Tail(), Text(requests[1].Messages.OfType<TailMessage>().First()));
    }

    [Fact]
    public async Task Every_request_is_compiled_and_recorded_before_it_is_sent()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "read", Read)), ModelScript.Say("Done."));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        IReadOnlyList<ModelRequest> requests = bench.Model.Requests;
        for (int at = 0; at < events.Count; at++)
        {
            if (events[at] is TurnModelRequested requested)
            {
                ContextCompiled compiled = Assert.IsType<ContextCompiled>(events[at - 1]);
                ModelRequest sent = requests[requested.Request - 1];
                Assert.Equal((requested.TurnId, requested.Request, requested.RequestDigest), (compiled.TurnId, compiled.Request, compiled.RequestDigest));
                Assert.Equal(ModelCodec.RequestDigest(sent), requested.RequestDigest);
                Assert.Equal(sent.Messages.Count - 1, compiled.Stats.Messages);
                Assert.Equal(ModelCodec.EncodeMessage(sent.Messages[^1]).Length, compiled.Stats.TailBytes);
                Assert.Equal(sent.Messages.Take(sent.Messages.Count - 1).Sum(static message => (long)ModelCodec.EncodeMessage(message).Length), compiled.Stats.HistoryBytes);
            }
        }

        Assert.Equal(2, events.OfType<TurnModelRequested>().Count());
        Assert.Equal(2, events.OfType<ContextCompiled>().Count());
    }

    [Fact]
    public async Task A_session_rebuilt_from_the_journal_continues_with_the_same_bytes()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", Read), ("c2", "nope", "{}")),
            ModelScript.Call(("c3", "write", """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""")),
            ModelScript.Call(("c4", "shell", Shell)),
            ModelScript.Say("Done."));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        bench.Presenter.Approve().Deny();
        SessionActor session = await bench.StartSessionAsync();
        SessionId id = session.SessionId;
        await session.PromptAsync("first", Ct);
        ModelRequest last = bench.Model.Requests[^1];

        await bench.CrashAndRestartAsync();
        bench.Answer(ModelScript.Say("Again."));
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("second", Ct);

        ModelRequest next = bench.Model.Requests[0];
        Assert.Empty(RequestPrefix.Problems([last, next]));
        Assert.Equal(last.Messages.Count + 3, next.Messages.Count);
        Assert.Equal([last.Tail(), "Done.", "second"], next.Messages.Skip(last.Messages.Count - 1).Take(3).Select(Text), StringComparer.Ordinal);
    }

    private static string Text(ModelMessage message) => message switch
    {
        UserMessage user => user.Text,
        TailMessage tail => tail.Text,
        AssistantMessage assistant => string.Concat(assistant.Blocks.OfType<TextBlock>().Select(static block => block.Text)),
        ToolResultMessage result => result.Content,
        _ => string.Empty,
    };
}
