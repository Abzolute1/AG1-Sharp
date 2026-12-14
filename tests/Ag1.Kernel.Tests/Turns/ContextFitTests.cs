using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The measured run of 2026-12-04 on a local Qwen 4 (rows D-P8-95, D-P8-96): a window of 90,112 tokens, an output limit of 32,768, and
/// text the server's tokenizer counted at about one and a half times the estimate. Fault 1: a turn that read eight log files, then their
/// middles, then asked the store for what it had set aside, ended with <c>AG1-CTX-001</c>. Fault 2: fourteen notes read one per request
/// were compacted every request or two. Both are played here at the journal's sizes against a server that counts as that one did.
/// </summary>
public sealed partial class ContextFitTests
{
    private const int Window = 90_112, Ceiling = 32_768;

    /// <summary>What the server counted against the estimate's third of the characters, as llama.cpp counted the run's logs and notes.</summary>
    private const decimal Density = 1.5m;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Fifteen_log_reads_and_four_reads_back_of_what_was_set_aside_go_on_in_the_window_and_the_model_gets_the_pages()
    {
        int[] middles = [1, 2, 3, 4, 5, 7, 8];
        var model = new CompactingModel(
            static (_, _) => Summary(),
            requests => Counted(requests[^1], Reads([.. Enumerable.Range(1, 8).Select(static one => Log(one))])),
            requests => Counted(requests[^1], Reads([.. middles.Select(static one => Middle(one))])),
            requests => Counted(requests[^1], ReadsBack(requests, 4)),
            requests => Counted(requests[^1], ModelScript.Say("logs/app-6.log holds error 4711.")));
        await using KernelBench bench = await Bench(model);
        for (int one = 1; one <= 8; one++)
        {
            // 360 lines of 27 KB, shaped when they arrive; the middles, lines 26 to 349, are just under the read tool's threshold.
            bench.Tools.Files[Log(one)] = LogText(one, 1, 360);
            bench.Tools.Files[Middle(one)] = LogText(one, 26, 349);
        }

        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Read the eight log files under logs with the read tool and say which one holds error 4711.", Ct);

        Assert.True(result.Outcome == TurnOutcome.EndTurn, result.ErrorMessage);
        Assert.Equal(4, model.Requests.Count);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        AssertEveryRequestFits(model, events);

        // The four pages read back are in the last request, whole: the model got what it asked the store for.
        ToolResultMessage[] pages = [.. model.Requests[^1].Messages.OfType<ToolResultMessage>().TakeLast(4)];
        Assert.All(pages, static page => Assert.Contains(" GET /orders/", page.Content, StringComparison.Ordinal));
        Assert.All(pages, static page => Assert.Contains("; next offset ", page.Content, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Fourteen_notes_read_one_per_request_are_worked_through_with_at_most_one_compaction_and_each_reduction_frees_room_for_another_note()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int one = 1; one <= 14; one++)
        {
            string note = Note(one);
            steps.Add(requests => Counted(requests[^1], Reads([note])));
        }

        steps.Add(static requests => Counted(requests[^1], ModelScript.Call(("w", "write", """{"path":"report.txt","content":"total: 609\nfiles: 14\n"}"""))));
        steps.Add(static requests => Counted(requests[^1], ModelScript.Say("Done: report.txt holds the total.")));
        var model = new CompactingModel(static (_, _) => Summary(), [.. steps]);
        await using KernelBench bench = await Bench(model);
        for (int one = 1; one <= 14; one++)
        {
            bench.Tools.Files[Note(one)] = NoteText(one);
        }

        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Read notes/01.txt to notes/14.txt one per call, add up the units shipped in each, and write report.txt.", Ct);

        Assert.True(result.Outcome == TurnOutcome.EndTurn, result.ErrorMessage);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        AssertEveryRequestFits(model, events);

        // The run compacted 6 to 9 times, each compaction freeing about 8,600 estimated tokens and leaving room for one note under the trigger of
        // 55,296. Now the output floor puts the trigger at 75,694, so the guard's rewrite comes first and frees what the protected window does not
        // hold: one rewrite every two reads, each freeing over 20,000 estimated tokens, and no summary at all. Whatever reduces the request here,
        // a rewrite or a summary, frees room for at least one more note.
        ContextRebased[] reductions = [.. events.OfType<ContextRebased>().Where(static rebase => rebase.Reason is RebaseReason.Pressure or RebaseReason.CompactionActivated)];
        Assert.True(events.OfType<CompactionActivated>().Count() <= 1, $"{events.OfType<CompactionActivated>().Count()} compactions");
        Assert.True(reductions.Length <= 6, $"{reductions.Length} reductions");
        Assert.All(reductions, static reduction => Assert.True(reduction.TokensBefore - reduction.TokensAfter >= 20_000, $"a {reduction.Reason} freed {reduction.TokensBefore - reduction.TokensAfter} tokens"));
        Assert.Equal(16, model.Requests.Count);
    }

    [Fact]
    public async Task A_small_prompt_is_sent_with_the_whole_output_limit_a_large_one_with_the_room_left_and_an_answer_cut_at_that_limit_runs_no_call()
    {
        const string Write = """{"path":"big.txt","content":"the first ten thousand lines"}""";
        var model = new CompactingModel(
            static (_, _) => Summary(),
            requests => Counted(requests[^1], Reads([.. Enumerable.Range(1, 5).Select(static one => Note(one))])),
            static requests => Counted(requests[^1], [new ToolCallStart("w", "write"), new ToolCallArgsDelta("w", Write), new ToolCallEnd("w"), new Usage(1, 1), new Stop(StopReason.MaxTokens)]),
            static requests => Counted(requests[^1], ModelScript.Say("I will write it in parts.")));
        await using KernelBench bench = await Bench(model);
        for (int one = 1; one <= 5; one++)
        {
            bench.Tools.Files[Note(one)] = NoteText(one);
        }

        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Read the five notes and write big.txt.", Ct);

        Assert.True(result.Outcome == TurnOutcome.EndTurn, result.ErrorMessage);
        AssertEveryRequestFits(model, await bench.EventsAsync(session.SessionId));
        Assert.Equal(Ceiling, model.Requests[0].MaxOutputTokens);
        int reduced = model.Requests[1].MaxOutputTokens;
        Assert.InRange(reduced, WorkingMemory.OutputFloor, Ceiling - 1);

        // The answer to the second request was cut at its smaller limit inside its write: the write did not run, and the model is told the limit it had.
        Assert.False(bench.Tools.Files.ContainsKey("big.txt"));
        ToolResultMessage told = model.Requests[2].Messages.OfType<ToolResultMessage>().Last();
        Assert.True(told.IsError);
        Assert.Contains($"Your answer reached its output limit of {reduced} tokens while this write call was being written, so the call was cut off and not run.", told.Content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task No_run_of_tool_results_of_any_size_ends_a_turn_with_AG1_CTX_001(int seed)
    {
        // Six answers of one to eight reads each, of files from 200 bytes to 150 KB, and a read back of what the latest request shows set aside.
        var dice = new Context.Properties.SessionDice(seed);
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int answer = 0; answer < 6; answer++)
        {
            string[] paths = [.. Enumerable.Range(0, dice.Next(1, 9)).Select(one => string.Create(CultureInfo.InvariantCulture, $"data/{answer}-{one}.log"))];
            foreach (string path in paths)
            {
                files[path] = LogText(answer, 1, Math.Max(3, dice.Next(200, 150_000) / 71));
            }

            steps.Add(requests => Counted(requests[^1], Reads(paths)));
            if (answer % 2 == 1)
            {
                steps.Add(static requests => Counted(requests[^1], ReadsBack(requests, 3)));
            }
        }

        steps.Add(static requests => Counted(requests[^1], ModelScript.Say("Done.")));
        var model = new CompactingModel(static (_, _) => Summary(), [.. steps]);
        await using KernelBench bench = await Bench(model);
        foreach ((string path, string text) in files)
        {
            bench.Tools.Files[path] = text;
        }

        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Read the data files and say what they hold.", Ct);

        Assert.True(result.Outcome == TurnOutcome.EndTurn, result.ErrorMessage);
        AssertEveryRequestFits(model, await bench.EventsAsync(session.SessionId));
    }

    /// <summary>Every request went out with the output limit it had room for, by the server's count, never below the floor nor above the ceiling.</summary>
    private static void AssertEveryRequestFits(CompactingModel model, IReadOnlyList<EventPayload> events)
    {
        Assert.DoesNotContain(events.OfType<TurnEnded>(), static ended => ended.Outcome == TurnOutcome.Failed);
        foreach (ModelRequest request in model.Requests)
        {
            Assert.InRange(request.MaxOutputTokens, WorkingMemory.OutputFloor, Ceiling);
            Assert.True(Count(request) + request.MaxOutputTokens <= Window, $"a request of {Count(request)} tokens was sent with an output limit of {request.MaxOutputTokens}");
        }

        Assert.All(events.OfType<ContextCompiled>(), static compiled => Assert.InRange(compiled.Parts!.MaxOutputTokens, WorkingMemory.OutputFloor, Ceiling));
    }

    private static async Task<KernelBench> Bench(CompactingModel model)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with
        {
            MaxOutputTokens = Ceiling,
            CalibrateTokens = true,
            Context = bench.Options.Context with { WindowTokens = Window },
            Provider = ProviderProfile.LocalDefault,
            Working = new Kernel.Context.Working.WorkingSetting(WorkingMode.Auto),
        };
        bench.Tokens = new Server();
        return bench;
    }

    /// <summary>The server's count of a request: what its tokenizer counts of the text the wire sends, and a template's tokens a message.</summary>
    private static int Count(ModelRequest request) =>
        Server.Tokens(ExactCount.Text(request, ProviderProfile.LocalDefault)) + (ExactCount.TemplateTokensPerMessage * (request.Messages.Count + 1));

    /// <summary><paramref name="events"/> with the usage the server reports for <paramref name="request"/>.</summary>
    private static IReadOnlyList<ModelEvent> Counted(ModelRequest request, IReadOnlyList<ModelEvent> events) =>
        [.. events.Select(one => one is Usage usage ? usage with { Input = Count(request) } : one)];

    private static IReadOnlyList<ModelEvent> Reads(IReadOnlyList<string> paths) =>
        ModelScript.Call([.. paths.Select(static path => ("r_" + path.Replace('/', '_').Replace('.', '_'), "read", $$"""{"path":"{{path}}"}"""))]);

    /// <summary>
    /// Reads back, by artifact, up to <paramref name="most"/> of the newest results the latest request shows set aside: what the run's model
    /// asked the store for. When none is set aside, the store's list.
    /// </summary>
    private static IReadOnlyList<ModelEvent> ReadsBack(IReadOnlyList<ModelRequest> requests, int most)
    {
        string[] ids = [.. requests[^1].Messages.OfType<ToolResultMessage>().Reverse()
            .Select(static result => ArtifactId().Match(result.Content))
            .Where(static match => match.Success)
            .Select(static match => match.Groups["id"].Value)
            .Distinct(StringComparer.Ordinal)
            .Take(most)];
        string prefix = "b" + requests.Count.ToString(CultureInfo.InvariantCulture) + "_";
        return ids.Length == 0
            ? ModelScript.Call((prefix + "list", "artifact", """{"op":"list"}"""))
            : ModelScript.Call([.. ids.Select((id, index) => (prefix + index.ToString(CultureInfo.InvariantCulture), "artifact", $$"""{"op":"read","id":"{{id}}"}"""))]);
    }

    private static IReadOnlyList<ModelEvent> Summary() =>
        ModelScript.Call(("s1", "submit_summary", "{\"objective\":\"Read the files.\",\"currentState\":\"Some read.\",\"nextSteps\":[\"Read the rest.\"],\"failedApproaches\":[],\"decisions\":[],\"openItems\":[],\"fileRefs\":[],\"evidenceRefs\":[]}"));

    private static string Log(int one) => "logs/app-" + one.ToString(CultureInfo.InvariantCulture) + ".log";

    private static string Middle(int one) => "logs/app-" + one.ToString(CultureInfo.InvariantCulture) + ".mid";

    private static string Note(int one) => "notes/" + one.ToString("D2", CultureInfo.InvariantCulture) + ".txt";

    /// <summary>Lines <paramref name="first"/> to <paramref name="last"/> of a log of 71 bytes a line; file 6 holds error 4711 in its middle.</summary>
    private static string LogText(int file, int first, int last)
    {
        var text = new StringBuilder();
        for (int line = first; line <= last; line++)
        {
            string level = file == 6 && line == 180 ? "ERROR 4711" : "INFO";
            text.Append(CultureInfo.InvariantCulture, $"2026-12-04T10:{line / 60:D2}:{line % 60:D2}.{line * 7 % 1000:D3}Z {level} [w{file}] req {line * 7919 % 65536:x4} GET /orders/{line:D5} ok {line % 97:D2} ms\n");
        }

        return text.ToString();
    }

    /// <summary>A note of about 21 KB in 172 lines, one of which says how many units were shipped.</summary>
    private static string NoteText(int file)
    {
        var text = new StringBuilder();
        for (int line = 1; line <= 172; line++)
        {
            text.Append(line == 90
                ? string.Create(CultureInfo.InvariantCulture, $"units shipped: {file * 7}\n")
                : string.Create(CultureInfo.InvariantCulture, $"note {file:D2} line {line:D3}: the depot logged crates, pallets, returns and damaged goods for week {line % 52:D2} in the regional ledger of the north yard\n"));
        }

        return text.ToString();
    }

    [GeneratedRegex("artifact: (?<id>art_[0-9a-f]{32})", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, 1_000)]
    private static partial Regex ArtifactId();

    /// <summary>A local server's tokenizer: one and a half times a third of the characters.</summary>
    private sealed class Server : Domain.Ports.ITokenCounter
    {
        public static int Tokens(string text) => (int)Math.Ceiling(text.Length / 3m * Density);

        public Task<int?> CountAsync(string text, ProviderProfile profile, CancellationToken cancellationToken) => Task.FromResult<int?>(Tokens(text));
    }
}
