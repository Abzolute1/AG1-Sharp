using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Kernel;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Sessions;
#if LATER_BUILD
using Ag1.Kernel.Tests.Support;
#endif
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;

namespace Ag1.TwoBuild;

/// <summary>
/// The two-build replay test (design spec AC-4.29, gate step G6 "two-build replay"). This file is compiled
/// into two executables together with the kernel's sources: once as they are, and once with another renderer in
/// the kernel's place. The two share no process and no memory, only a directory: one build writes a session
/// into a journal there and notes every request it sent, byte for byte; the other puts those requests together
/// again from the journal alone and goes on with the session.
/// </summary>
/// <remarks>
/// <c>write DIR</c> runs two turns of a hard session (stubs with salient lines, a payload reference, evictions,
/// pruning, a marker) and saves what was sent; <c>write-compacted DIR</c> runs a session that is compacted (audit 2026-12-02,
/// V2). <c>replay DIR</c> puts every saved request together again and
/// fails on the first byte that differs. <c>continue DIR</c> reopens the session, runs one more turn, checks
/// that the history it sends is the history that was sent before, and saves the new requests.
/// </remarks>
internal static class Harness
{
#if LATER_BUILD
    internal const string Build = "later build";
#else
    internal const string Build = "this build";
#endif

    /// <summary>Each process draws its identifiers from a range of its own, far above what the processes before it used.</summary>
    internal const long IdsPerProcess = 1_000_000;

    // The room a request leaves for the conversation, after its fixed head (the system prompt and the tool definitions):
    // small enough that the earlier build runs under pressure throughout, each of its requests reducing or rebasing,
    // and large enough that the later build's first request needs no reduction of its own, so the earlier history stands
    // unchanged in it. The window is derived from the head, so that a tool added to the catalog leaves this room as it
    // was (P4 steps 9 and 10 each added one; a fixed window of 16,000 tokens then left too little; plan revisions 48, 49).
    // 3,531 is the room of the configuration this scenario was tuned with: 16 tools, a head of 6,389 tokens, a window
    // of 16,000 and its target of 9,920. With 16 tools the window is 16,000 again.
    private const int HistoryRoom = 3_531;

    /// <summary>
    /// The working target is 62 % of the window (contract 20): the window whose target is the head plus <see cref="HistoryRoom"/>, or
    /// twice the head when that is more: a profile whose head is more than half its target is refused (audit 2026-12-02, V4).
    /// </summary>
    internal static readonly int Window = (int)Math.Ceiling((HeadTokens() + Math.Max(HistoryRoom, HeadTokens() + 1)) / 0.62m);

    /// <summary>
    /// The window of the compacting session (audit 2026-12-02, V2): a target of twice the head and 1,000 tokens, so that three reads of
    /// just under a quarter of it, which the protected window keeps, with the head are above it, and only a summary can help.
    /// </summary>
    private static readonly int CompactingWindow = (int)Math.Ceiling(((2 * HeadTokens(plainSession: true)) + 1_000) / 0.62m);

    /// <summary>The size of each read of the compacting session: just under a quarter of its target, so that it arrives whole.</summary>
    internal static readonly int CompactingRead = (ContextBudget.From(new CompilerOptions(CompactingWindow), 4_096).ResultCap - 200) * 3;

    internal static readonly byte[] BoundaryKey = [.. Enumerable.Range(1, 32).Select(static value => (byte)value)];

    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 2 || args[0] is not ("write" or "write-compacted" or "replay" or "continue"))
        {
            await Console.Error.WriteLineAsync("usage: write|write-compacted|replay|continue <directory>").ConfigureAwait(false);
            return 2;
        }

        string? problem;
        try
        {
            problem = args[0] switch
            {
                "write" => await WriteAsync(args[1]).ConfigureAwait(false),
                "write-compacted" => await WriteCompactedAsync(args[1]).ConfigureAwait(false),
                "replay" => await ReplayAsync(args[1]).ConfigureAwait(false),
                _ => await ContinueAsync(args[1]).ConfigureAwait(false),
            };
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            problem = $"{error.GetType().Name}: {error.Message}";
        }

        await Console.Out.WriteLineAsync($"{Build}: {args[0]}: {problem ?? "ok"}").ConfigureAwait(false);
        return problem is null ? 0 : 1;
    }

    /// <summary>The estimated tokens of a request's fixed head under the default catalog: a third of its UTF-16 units, as the budget estimates.</summary>
    private static int HeadTokens(bool plainSession = false)
    {
        // The compacting fixture must overflow with just the tools a plain session sees. Counting
        // preview and goal-only tools here made the window too large to ever request a summary.
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        if (plainSession)
        {
            hidden.UnionWith(ShownTools.Hidden(new SessionRecord(new SessionId(1)), new KernelOptions(BoundaryKey)));
            hidden.UnionWith(OfferedCatalog.PreviewTools);
        }

        byte[] tools = ModelCodec.EncodeTools([.. ToolCatalog.CreateDefault().Entries.Where(entry => !hidden.Contains(entry.Name)).Select(static entry => entry.ToDefinition())]);
        int units = Kernel.Context.SystemPrompt.Text.Length + Encoding.UTF8.GetCharCount(tools);
        return (units + 2) / 3;
    }

    private static async Task<string?> WriteAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        await using Bench bench = await Bench.OpenAsync(directory, Script()).ConfigureAwait(false);
        await using SessionActor session = await SessionActor.CreateAsync(bench.Ports, bench.Options, WorkspaceId.New(bench.Ids), bench.Presenter, observer: null, CancellationToken.None).ConfigureAwait(false);
        TurnResult first = await session.PromptAsync("search and read", CancellationToken.None).ConfigureAwait(false);
        TurnResult second = await session.PromptAsync("write it, then read on", CancellationToken.None).ConfigureAwait(false);
        if (first.Outcome != TurnOutcome.EndTurn || second.Outcome != TurnOutcome.EndTurn)
        {
            return $"the turns ended {first.Outcome} and {second.Outcome}";
        }

        await File.WriteAllTextAsync(Path.Combine(directory, "session.txt"), session.SessionId.ToString()).ConfigureAwait(false);
        Sent.Save(directory, bench.Model.Requests, append: false);
        return bench.Model.Requests.Count >= 20 ? null : $"only {bench.Model.Requests.Count} requests were sent";
    }

    /// <summary>
    /// A session that is compacted (audit 2026-12-02, V2): four reads in one turn bring a request over its target with protected
    /// content, the model is asked for a summary, and it is activated; a second turn goes on from it. Its window is noted in the
    /// directory, so that every build reopens it under the same configuration key.
    /// </summary>
    private static async Task<string?> WriteCompactedAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "window.txt"), CompactingWindow.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await using Bench bench = await Bench.OpenAsync(
            directory,
            ModelScript.Call(("b1", "read", """{"path":"big1.txt"}""")),
            ModelScript.Call(("b2", "read", """{"path":"big2.txt"}""")),
            ModelScript.Call(("b3", "read", """{"path":"big3.txt"}""")),
            ModelScript.Call(("b4", "read", """{"path":"big4.txt"}""")),
            ModelScript.Say("Read them."),
            ModelScript.Call(("f1", "read", """{"path":"f1.txt"}""")),
            ModelScript.Say("Two.")).ConfigureAwait(false);
        await using SessionActor session = await SessionActor.CreateAsync(bench.Ports, bench.Options, WorkspaceId.New(bench.Ids), bench.Presenter, observer: null, CancellationToken.None).ConfigureAwait(false);
        TurnResult first = await session.PromptAsync("read the big files", CancellationToken.None).ConfigureAwait(false);
        TurnResult second = await session.PromptAsync("and one more", CancellationToken.None).ConfigureAwait(false);
        if (first.Outcome != TurnOutcome.EndTurn || second.Outcome != TurnOutcome.EndTurn)
        {
            return $"the turns ended {first.Outcome} ({first.ErrorMessage}) and {second.Outcome} ({second.ErrorMessage})";
        }

        await File.WriteAllTextAsync(Path.Combine(directory, "session.txt"), session.SessionId.ToString()).ConfigureAwait(false);
        Sent.Save(directory, bench.Model.Requests, append: false);
        IReadOnlyList<JournalEvent> events = await bench.Ports.Reader.ReadStreamAsync(StreamId.ForSession(session.SessionId), StreamVersion.Empty, 1_000, CancellationToken.None).ConfigureAwait(false);
        return events.Any(static stored => string.Equals(stored.Type, EventTypes.CompactionActivated, StringComparison.Ordinal)) && bench.Summaries > 0
            ? null
            : "the session was never compacted";
    }

    private static async Task<string?> ReplayAsync(string directory)
    {
        SessionId session = SessionId.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "session.txt")).ConfigureAwait(false));
        IReadOnlyList<Sent> sent = Sent.Load(directory);
        IReadOnlyList<ReplayedRequest> replayed;
        await using (Bench bench = await Bench.OpenAsync(directory).ConfigureAwait(false))
        {
            replayed = await ContextReplay.ReplayAsync(bench.Ports.Reader, bench.Ports.Blobs, session, CancellationToken.None).ConfigureAwait(false);
        }

        if (replayed.Count != sent.Count)
        {
            return $"{sent.Count} requests were sent and {replayed.Count} are put together again";
        }

        for (int at = 0; at < sent.Count; at++)
        {
            if (replayed[at].Request is not { } request || !string.Equals(replayed[at].Digest.ToString(), sent[at].Digest, StringComparison.Ordinal) || !sent[at].SameAs(request))
            {
                return string.Create(CultureInfo.InvariantCulture, $"request {at + 1} is not, byte for byte, the request that was sent");
            }
        }

        JournalVerification verification = SqliteJournal.Verify(Path.Combine(directory, "journal"), CancellationToken.None);
        return verification.IsValid ? null : $"the journal does not verify: {verification.Detail}";
    }

    private static async Task<string?> ContinueAsync(string directory)
    {
        SessionId id = SessionId.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "session.txt")).ConfigureAwait(false));
        Sent last = Sent.Load(directory)[^1];
        await using Bench bench = await Bench.OpenAsync(
            directory,
            ModelScript.Call(("n1", "read", """{"path":"f20.txt"}""")),
            ModelScript.Call(("n2", "grep", """{"pattern":"n2"}""")),
            ModelScript.Say("Three.")).ConfigureAwait(false);
        await using SessionActor session = await SessionActor.OpenAsync(bench.Ports, bench.Options, id, bench.Presenter, observer: null, CancellationToken.None).ConfigureAwait(false);
        await session.ResumeAsync(CancellationToken.None).ConfigureAwait(false);
        TurnResult turn = await session.PromptAsync("third", CancellationToken.None).ConfigureAwait(false);
        IReadOnlyList<ModelRequest> requests = bench.Model.Requests;
        if (turn.Outcome != TurnOutcome.EndTurn || requests.Count != 3)
        {
            return $"the turn ended {turn.Outcome} after {requests.Count} requests";
        }

        // The history the earlier build sent stands unchanged at the front, then the tail its last request sent, its closing answer
        // and the new prompt (audit 2026-12-02, V1).
        if (requests[0].Messages.Count != last.History.Count + 4 || !last.HistoryStandsIn(requests[0]))
        {
            return "the history that was sent before is not the history this build sends";
        }

        Sent.Save(directory, requests, append: true);
        return Wording(last.History.Count, requests);
    }

    /// <summary>What a build must have worded itself, and what it must not have: null when it is as it should be.</summary>
    private static string? Wording(int earlier, IReadOnlyList<ModelRequest> requests)
    {
#if LATER_BUILD
        string sign = Kernel.Context.FormRenderer.Sign;
        string tail = ((TailMessage)requests[0].Messages[^1]).Text;
        string[] before = [.. requests[0].Messages.Take(earlier).Select(Text)];
        if (!tail.Contains(sign, StringComparison.Ordinal) || !requests[^1].Messages.OfType<ToolResultMessage>().Any(static result => result.Content.Contains(MutatedCatalog.Sign, StringComparison.Ordinal)))
        {
            return "the later build worded nothing in its own way: it is not another build";
        }

        return before.Any(text => text.Contains(sign, StringComparison.Ordinal) || text.Contains(MutatedCatalog.Sign, StringComparison.Ordinal))
            ? "the later build worded again what the earlier build had sent"
            : null;
#else
        return earlier > 0 && requests.Count > 0 ? null : "nothing was sent";
#endif
    }

#if LATER_BUILD
    private static string Text(ModelMessage message) => message switch
    {
        UserMessage user => user.Text,
        TailMessage tail => tail.Text,
        ToolResultMessage result => result.Content,
        AssistantMessage answer => string.Concat(answer.Blocks.OfType<TextBlock>().Select(static block => block.Text)),
        _ => string.Empty,
    };
#endif

    /// <summary>Two turns of searches, reads and one large write, in a window so small that every rung up to pruning is used.</summary>
    private static IReadOnlyList<ModelEvent>[] Script()
    {
        string content = string.Concat(Enumerable.Range(0, 120).Select(static line => string.Create(CultureInfo.InvariantCulture, $"line {line}: text that is written to the file\n")));
        string write = $$"""{"path":"out.txt","content":"{{content.Replace("\n", "\\n", StringComparison.Ordinal)}}","expectedSha256":"absent"}""";
        return
        [
            .. Enumerable.Range(1, 6).SelectMany(static round => new[] { ModelScript.Call(($"g{round}", "grep", $$"""{"pattern":"g{{round}}"}""")), ModelScript.Call(($"c{round}", "read", $$"""{"path":"f{{round}}.txt"}""")) }),
            ModelScript.Say("One."),
            ModelScript.Call(("w1", "write", write)),
            .. Enumerable.Range(7, 8).Select(static round => ModelScript.Call(($"c{round}", "read", $$"""{"path":"f{{round}}.txt"}"""))),
            ModelScript.Say("Two."),
        ];
    }
}
