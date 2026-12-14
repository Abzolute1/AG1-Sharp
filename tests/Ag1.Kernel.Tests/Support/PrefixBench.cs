using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Working;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// The prompt-prefix bench (cache finding of 2026-12-11): a long goal on a local server's profile, worked the way the sprint of that
/// night worked it: a list of 47 items, then module after module of spec reads, file reads, writes, test runs and list updates, with
/// results of mixed sizes and reasoning in every answer, and every request captured as the OpenAI-compatible wire writes it. For each
/// pair of consecutive requests it measures how much of the earlier prompt the later one starts with, and what a server re-reads: one that
/// resumes at the first differing byte (llama.cpp), and one that resumes only from checkpoints it saved on a 4,096-token grid and at the
/// end of each prompt (Strata with the dev profile's dense checkpoints).
/// </summary>
internal static class PrefixBench
{
    /// <summary>The estimate's units per token, as the compiler counts.</summary>
    private const int Units = ContextBudget.UnitsPerToken;

    /// <summary>The checkpoint grid of the Strata model, in tokens.</summary>
    public const int Grid = 4_096;

    /// <summary>The profile of the bench: a server on this machine with the sprint's 131,072-token window.</summary>
    public static ProviderProfile Profile { get; } = ProviderProfile.LocalDefault with { ContextWindow = 131_072, MaxOutputTokens = 65_536 };

    /// <summary>Runs the goal for at least <paramref name="requests"/> requests; returns every request with what the compile said of it.</summary>
    /// <param name="requests">The fewest requests.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <param name="window">The model's window, in tokens.</param>
    /// <param name="working">A fixed working ceiling in tokens; null for Auto.</param>
    public static async Task<Run> RunAsync(int requests, CancellationToken cancellationToken, int window = 131_072, int? working = null)
    {
        // A smaller window keeps the sprint's output share: a quarter of the window, at most the sprint's 65,536.
        ProviderProfile profile = window == Profile.ContextWindow ? Profile : Profile with { ContextWindow = window, MaxOutputTokens = Math.Min(65_536, window / 4) };
        var plan = new Plan(seed: 11) { Profile = profile };
        var model = new ReactiveModel([.. Enumerable.Range(0, requests).Select(step => (Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>)(sent => plan.Answer(step, sent)))]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        plan.Bench = bench;
        bench.ModelOverride = model;
        bench.Options = bench.Options with
        {
            Provider = profile,
            Context = bench.Options.Context with { WindowTokens = profile.ContextWindow },
            MaxOutputTokens = KernelOptions.OutputLimitOf(profile),
            Working = working is { } ceiling ? new WorkingSetting(WorkingMode.Fixed, ceiling) : WorkingSetting.Auto,
            Effort = ModelEffort.High,
            ContinueGoals = true,
        };
        plan.Seed(bench.Tools);
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();
        Ag1.Kernel.Turns.TurnResult last = await session.StartGoalAsync(new GoalSpec(Plan.Objective, Plan.Criteria, GoalMode.Direct, Budgets: Plan.Budgets), cancellationToken);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        var compiled = new Dictionary<Sha256Digest, ContextCompiled>();
        foreach (ContextCompiled one in events.OfType<ContextCompiled>())
        {
            compiled[one.RequestDigest] = one;
        }

        var rebases = events.OfType<ContextRebased>().GroupBy(static rebase => (rebase.TurnId, rebase.Request)).ToDictionary(static group => group.Key, static group => group.First().Reason);
        var turns = events.OfType<TurnStarted>().Select(static started => started.TurnId).ToList();
        var sent = new List<Sent>();
        List<TurnOutcome> outcomes = [.. events.OfType<TurnEnded>().Select(static ended => ended.Outcome)];
        foreach (ModelRequest request in model.Requests.Take(requests))
        {
            ContextCompiled? one = compiled.GetValueOrDefault(ModelCodec.RequestDigest(request));
            string body = Encoding.UTF8.GetString(OpenAiRequest.Body(request, profile));
            RebaseReason? reason = one is not null && rebases.TryGetValue((one.TurnId, one.Request), out RebaseReason why) ? why : null;
            sent.Add(new Sent(request, Prompt(body), one is null ? 0 : turns.IndexOf(one.TurnId) + 1, one?.Request ?? 0, reason, one?.Stats.HistoryBytes ?? 0, one?.Stats.TailBytes ?? 0) { Target = one?.Compile?.Target ?? 0, Fixed = one?.Compile?.FixedTokens ?? 0, Correction = one?.Compile?.Correction ?? 0 });
        }

        return new Run(sent, outcomes) { Last = $"{last.Outcome} {last.Error} {last.ErrorMessage}", Window = window };
    }

    /// <summary>What a server reads of <paramref name="request"/> sent to the bench's profile.</summary>
    public static string PromptOf(ModelRequest request) => Prompt(Encoding.UTF8.GetString(OpenAiRequest.Body(request, Profile)));

    /// <summary>
    /// The requests of <paramref name="requests"/>, in order, that are not the one before them with only new messages after it: each as its
    /// position and how many units of the earlier prompt it keeps of how many.
    /// </summary>
    public static IReadOnlyList<string> NotExtending(IReadOnlyList<ModelRequest> requests)
    {
        string[] prompts = [.. requests.Select(PromptOf)];
        return [.. Enumerable.Range(1, Math.Max(0, prompts.Length - 1))
            .Where(index => Common(prompts[index - 1], prompts[index]) < prompts[index - 1].Length)
            .Select(index => string.Create(CultureInfo.InvariantCulture, $"request {index + 1} keeps {Common(prompts[index - 1], prompts[index])} of {prompts[index - 1].Length}"))];
    }

    /// <summary>The sections whose distance from the end of the prompt is measured: mode and notices, the goal, the tasks, the list, the focus, the checkpoint.</summary>
    public static readonly string[] Sections = ["harness-state", "goal", "task_state", "todo", "focus", "progress_checkpoint"];

    /// <summary>
    /// For each of <see cref="Sections"/> that <paramref name="request"/> shows, how far back from the end of its prompt its nearest copy begins,
    /// in estimated tokens of what is sent (<see cref="TailText.SentUnits"/>), with states written as <see cref="TailText.InPlace"/> writes
    /// them under <paramref name="wholeAfter"/>.
    /// </summary>
    public static Dictionary<string, long> Reach(ModelRequest request, int? wholeAfter)
    {
        IReadOnlyList<ModelMessage> written = TailText.InPlace(request.Messages, wholeAfter);
        var reach = new Dictionary<string, long>(StringComparer.Ordinal);
        long after = 0;
        for (int index = written.Count - 1; index >= 0; index--)
        {
            if (written[index] is TailMessage state)
            {
                foreach (string name in Sections.Where(name => !reach.ContainsKey(name)))
                {
                    int at = state.Text.StartsWith($"<{name}>\n", StringComparison.Ordinal) ? 0 : state.Text.IndexOf($"\n<{name}>\n", StringComparison.Ordinal);
                    if (at >= 0)
                    {
                        reach[name] = Tokens(after + state.Text.Length - at);
                    }
                }
            }

            after += TailText.SentUnits(written[index]);
        }

        return reach;
    }

    /// <summary>What a server reads of a prompt: the body up to the end of its messages, the request's own members left out.</summary>
    private static string Prompt(string body)
    {
        int end = body.LastIndexOf("],\"stream\":true", StringComparison.Ordinal);
        return end < 0 ? body : body[..end];
    }

    /// <summary>The length of the common prefix of two prompts, in UTF-16 units.</summary>
    public static int Common(string one, string other) => one.AsSpan().CommonPrefixLength(other);

    /// <summary>Units as estimated tokens.</summary>
    public static long Tokens(long units) => (units + Units - 1) / Units;

    /// <summary>One request as it was sent, with where it stands.</summary>
    internal sealed record Sent(ModelRequest Request, string Prompt, int Turn, int Number, RebaseReason? Rebase, long HistoryBytes, long TailBytes)
    {
        /// <summary>Where the request's live tail, its last message, begins in its prompt.</summary>
        public int TailStart { get; } = Prompt.LastIndexOf(",{\"role\":\"user\"", StringComparison.Ordinal) is var at and >= 0 ? at : Prompt.Length;

        /// <summary>The working target the request was compiled under, in tokens; 0 when no compile is known for it.</summary>
        public long Target { get; init; }

        /// <summary>The fixed cost <c>F</c> the compile counted, in estimated tokens.</summary>
        public long Fixed { get; init; }

        /// <summary>The correction the compile's estimate stood with (audit 2026-12-02, V13), in estimated tokens.</summary>
        public long Correction { get; init; }
    }

    /// <summary>A run: every request, and how each turn ended.</summary>
    internal sealed record Run(IReadOnlyList<Sent> Requests, IReadOnlyList<TurnOutcome> Outcomes)
    {
        /// <summary>How the last turn ended, with its error when it failed.</summary>
        public string Last { get; init; } = string.Empty;

        /// <summary>The window the run had, in tokens.</summary>
        public int Window { get; init; }

        /// <summary>
        /// Where a prompt's estimated tokens go, on average over the run's requests, as the wire writes them: the head (the system prompt and
        /// the tools, what the prompt holds besides its messages), the user's messages, the answers (text and calls), the tool results, the
        /// earlier states kept and the live state; then the kept states by section; then a round's mean size (a round is an answer and what
        /// follows it up to the next answer).
        /// </summary>
        public string Breakdown(string wire)
        {
            bool keeps = (Profile with { ContextWindow = Window }).KeepsHarnessStates;
            var parts = new Dictionary<string, double>(StringComparer.Ordinal);
            var sections = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (Sent sent in Requests)
            {
                IReadOnlyList<ModelMessage> written = keeps ? TailText.InPlace(sent.Request.Messages, TailText.LocalWholeAfter) : sent.Request.Messages;
                long messages = 0;
                for (int index = 0; index < written.Count; index++)
                {
                    ModelMessage message = written[index];
                    bool live = index == written.Count - 1;
                    if (message is TailMessage && !keeps && !live)
                    {
                        continue;
                    }

                    string part = message switch
                    {
                        UserMessage => "user",
                        AssistantMessage => "answers",
                        ToolResultMessage => "results",
                        TailMessage when live => "live state",
                        _ => "kept states",
                    };
                    int units = TailText.SentUnits(message);
                    messages += units;
                    parts[part] = parts.GetValueOrDefault(part) + units;
                    if (message is TailMessage kept && !live)
                    {
                        foreach ((string name, int size) in SectionSizes(kept.Text))
                        {
                            sections[name] = sections.GetValueOrDefault(name) + size;
                        }
                    }
                }

                parts["head and framing"] = parts.GetValueOrDefault("head and framing") + Math.Max(0, sent.Prompt.Length - messages);
            }

            double count = Requests.Count;
            double rounds = Requests.Average(static sent => sent.Request.Messages.Count(static message => message is AssistantMessage));
            double history = parts.Where(static part => part.Key is not "head and framing" and not "live state").Sum(static part => part.Value) / count;
            var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"{Window} {wire}: mean prompt {Tokens((long)(parts.Values.Sum() / count))} est. tokens, rounds {rounds:0.0}, history {Tokens((long)history)}, a round {Tokens((long)(history / Math.Max(1, rounds)))}\n"));
            foreach ((string name, double units) in parts.OrderByDescending(static part => part.Value))
            {
                text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  {name,-18} {Tokens((long)(units / count)),7}"));
            }

            foreach ((string name, double units) in sections.OrderByDescending(static section => section.Value))
            {
                text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"    kept {name,-20} {Tokens((long)(units / count)),7}"));
            }

            return text.ToString();
        }

        /// <summary>The units of each section of a state as written, its first line (a header) under its own name.</summary>
        private static IEnumerable<(string Name, int Units)> SectionSizes(string state)
        {
            string? name = null;
            int units = 0;
            foreach (string line in state.Split('\n'))
            {
                if (name is null && line.StartsWith('['))
                {
                    yield return ("header", line.Length + 1);
                    continue;
                }

                if (name is null && line.Length > 2 && line[0] == '<' && line[^1] == '>')
                {
                    name = line[1..^1];
                    units = 0;
                }

                units += line.Length + 1;
                if (name is not null && string.Equals(line, "</" + name + ">", StringComparison.Ordinal))
                {
                    yield return (name, units);
                    name = null;
                }
            }
        }

        /// <summary>
        /// One line for a sweep over windows and wires: the share each server re-reads, rewrites per 100 requests, the rounds of history a
        /// request shows on average, the largest prompt against the window, and the turns that failed.
        /// </summary>
        public string SweepLine(string wire)
        {
            IReadOnlyList<Row> rows = Rows();
            if (rows.Count == 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{Window,7} {wire,-4} requests {Requests.Count,3}: {Last}");
            }

            long prompts = rows.Sum(static row => row.Later);
            double rounds = Requests.Average(static sent => sent.Request.Messages.Count(static message => message is AssistantMessage));
            bool keeps = (Profile with { ContextWindow = Window }).KeepsHarnessStates;
            long[] states = !keeps ? [0] : [.. Requests.Select(static sent => Tokens(TailText.InPlace(sent.Request.Messages, TailText.LocalWholeAfter).OfType<TailMessage>().SkipLast(1).Sum(static state => (long)state.Text.Length)))];
            long kept = (long)states.Average();
            return string.Create(CultureInfo.InvariantCulture,
                $"{Window,7} {wire,-4} requests {Requests.Count,3}  strata {Share(rows.Sum(static row => row.Strata), prompts),6}  strata+tail-role {Share(Rows(tailRole: true).Sum(static row => row.Strata), prompts),6}  exact {Share(rows.Sum(static row => row.Reread), prompts),6}  rewrites/100 {100.0 * rows.Count(static row => row.Rebase is not null) / Requests.Count,5:0.0}  rounds {rounds,5:0.0}  states kept {kept,6} (max {states.Max()})  target {Requests.Min(static sent => sent.Target)}-{Requests.Max(static sent => sent.Target)}  F {Requests.Average(static sent => sent.Fixed):0}  correction {Requests.Average(static sent => sent.Correction):0}  mean prompt {prompts / Math.Max(1, rows.Count),6}  max prompt {rows.Max(static row => row.Later),6}  failed turns {Outcomes.Count(static outcome => outcome == TurnOutcome.Failed)} ({Last})");
        }

        /// <summary>
        /// The rows of the table, one per request after the first. With <paramref name="tailRole"/>, the checkpoint server keeps its
        /// conversation checkpoint in front of the prompt's last user turn, the live state, instead of at its end: Strata's
        /// <c>--tail-role-token</c> with the id of <c>user</c>, if the engine takes a trailing turn of any length.
        /// </summary>
        public IReadOnlyList<Row> Rows(bool tailRole = false)
        {
            var rows = new List<Row>();
            var checkpoints = new SortedSet<long>();
            long cachedEnd = 0;
            for (int index = 0; index < Requests.Count; index++)
            {
                Sent now = Requests[index];
                long length = Tokens(now.Prompt.Length);
                long end = tailRole ? Tokens(now.TailStart) : length;
                if (index == 0)
                {
                    Save(checkpoints, 0, length, end);
                    cachedEnd = length;
                    continue;
                }

                Sent before = Requests[index - 1];
                int common = Common(before.Prompt, now.Prompt);
                long prefix = Tokens(common);

                // Strata: the latest checkpoint at or before the first differing token; the end of the last prompt is one of them.
                long resume = checkpoints.GetViewBetween(0, prefix).DefaultIfEmpty(0).Max();
                checkpoints.RemoveWhere(point => point > resume);
                Save(checkpoints, resume, length, end);
                cachedEnd = length;
                rows.Add(new Row(
                    index + 1,
                    now.Turn,
                    now.Number,
                    now.Rebase,
                    Tokens(before.Prompt.Length),
                    prefix,
                    length,
                    Tokens(before.TailStart),
                    length - prefix,
                    length - resume,
                    common >= before.TailStart,
                    Tokens(now.Prompt.Length - now.TailStart)));
            }

            return rows;
        }

        /// <summary>
        /// The checkpoints a read from <paramref name="from"/> to <paramref name="to"/> leaves: each grid line it passes, and the conversation
        /// checkpoint at <paramref name="conversation"/>.
        /// </summary>
        private static void Save(SortedSet<long> checkpoints, long from, long to, long conversation)
        {
            for (long point = (from / Grid + 1) * Grid; point < to; point += Grid)
            {
                checkpoints.Add(point);
            }

            checkpoints.Add(conversation);
        }

        /// <summary>The table, and its totals.</summary>
        public string Table()
        {
            IReadOnlyList<Row> rows = Rows();
            var text = new StringBuilder();
            text.AppendLine("  # turn/req rebase        earlier  common  later  tail@   reread  strata  extends  live-tail");
            foreach (Row row in rows)
            {
                text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{row.Index,3} {row.Turn,2}/{row.Number,-3} {(row.Rebase?.ToString() ?? "-"),-12} {row.Earlier,7} {row.Common,7} {row.Later,7} {row.EarlierTailStart,7} {row.Reread,7} {row.Strata,7}  {(row.Extends ? "yes" : "NO "),-7}  {row.LiveTail,6}"));
            }

            text.AppendLine(Summary());
            return text.ToString();
        }

        /// <summary>The totals: requests, prompt tokens, and the share each server re-reads, with and without the rewrite points.</summary>
        public string Summary()
        {
            IReadOnlyList<Row> rows = Rows();
            Row[] between = [.. rows.Where(static row => row.Rebase is null && row.Number != 1)];
            long prompts = rows.Sum(static row => row.Later);
            long reread = rows.Sum(static row => row.Reread);
            long strata = rows.Sum(static row => row.Strata);
            long betweenPrompts = between.Sum(static row => row.Later);
            return string.Create(CultureInfo.InvariantCulture, $"""
                requests {rows.Count + 1}, turns {Outcomes.Count} ({string.Join(", ", Outcomes)}; last: {Last}), rewrite points {rows.Count(static row => row.Rebase is not null)}, turn starts {rows.Count(static row => row.Number == 1)}
                mean prompt {prompts / Math.Max(1, rows.Count)} est. tokens; mean live tail {(long)rows.Average(static row => row.LiveTail)}; mean history bytes {(long)Requests.Average(static sent => sent.HistoryBytes)}, max {Requests.Max(static sent => sent.HistoryBytes)}
                exact-prefix server: re-read {reread} of {prompts} ({Share(reread, prompts)}), mean {reread / Math.Max(1, rows.Count)} per request; between rewrite points {Share(between.Sum(static row => row.Reread), betweenPrompts)}, mean {between.Sum(static row => row.Reread) / Math.Max(1, between.Length)}
                checkpoint server (4,096 grid): re-read {strata} of {prompts} ({Share(strata, prompts)}), mean {strata / Math.Max(1, rows.Count)} per request; between rewrite points {Share(between.Sum(static row => row.Strata), betweenPrompts)}, mean {between.Sum(static row => row.Strata) / Math.Max(1, between.Length)}
                of the earlier prompt lost between rewrite points: mean {between.Sum(static row => row.Earlier - row.Common) / Math.Max(1, between.Length)} (exact), {between.Sum(static row => row.Earlier - (row.Later - row.Strata)) / Math.Max(1, between.Length)} (checkpoints); requests that are not an extension before the earlier tail: {between.Count(static row => !row.Extends)}
                """);
        }

        /// <summary>
        /// For each section, the median, 90th percentile and largest distance back to its nearest copy over every request, under
        /// <paramref name="wholeAfter"/>; and what the state of each request costs as written, on average and at most.
        /// </summary>
        public string ReachTable(int? wholeAfter)
        {
            Dictionary<string, long>[] reaches = [.. Requests.Select(sent => Reach(sent.Request, wholeAfter))];
            var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"whole again after {(wholeAfter is { } units ? Tokens(units).ToString(CultureInfo.InvariantCulture) : "never")} est. tokens\n"));
            foreach (string name in Sections)
            {
                long[] all = [.. reaches.Where(reach => reach.ContainsKey(name)).Select(reach => reach[name]).Order()];
                text.AppendLine(all.Length == 0
                    ? $"  {name,-20} not shown"
                    : string.Create(CultureInfo.InvariantCulture, $"  {name,-20} in {all.Length,3} requests: median {all[all.Length / 2],6}, p90 {all[Math.Min(all.Length - 1, all.Length * 9 / 10)],6}, max {all[^1],6}"));
            }

            long[] kept = [.. Requests.Select(sent => Tokens(TailText.InPlace(sent.Request.Messages, wholeAfter).OfType<TailMessage>().SkipLast(1).Sum(static state => (long)state.Text.Length)))];
            long[] prompts = [.. Requests.Select(sent => Tokens(sent.Prompt.Length))];
            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  the earlier states kept in a prompt: mean {kept.Average():0} est. tokens ({100.0 * kept.Sum() / prompts.Sum():0.0} % of the prompts), max {kept.Max()}"));
            long[] states = [.. Requests.Select(sent => Tokens(((TailMessage)TailText.InPlace(sent.Request.Messages, wholeAfter)[^1]).Text.Length))];
            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  the newest state as written: mean {states.Average():0} est. tokens, max {states.Max()}; written whole in {Requests.Count(sent => !((TailMessage)TailText.InPlace(sent.Request.Messages, wholeAfter)[^1]).Text.StartsWith('[') )} of {Requests.Count} requests"));
            return text.ToString();
        }

        private static string Share(long part, long whole) => whole == 0 ? "0 %" : string.Create(CultureInfo.InvariantCulture, $"{100m * part / whole:0.0} %");
    }

    /// <summary>One pair of consecutive requests, in estimated tokens.</summary>
    internal sealed record Row(int Index, int Turn, int Number, RebaseReason? Rebase, long Earlier, long Common, long Later, long EarlierTailStart, long Reread, long Strata, bool Extends, long LiveTail);

    /// <summary>The scripted work: deterministic from its seed.</summary>
    private sealed class Plan(int seed)
    {
        public const string Objective =
            "Build Toolwick, a dependency-free lending manager for a community tool library, exactly as SPEC.md describes it: every module of "
            + "section 1.3 with the exports, signatures, numbered rules, exact output strings and error messages its section gives, the command "
            + "bin/toolwick.mjs with every subcommand of sections 48 to 50, and a node:test suite under test/ that covers every module and its "
            + "worked examples. Use only modules built into Node; do not change package.json or the sample library in library/. Work module by "
            + "module in the order of the phases of section 2: write the module, write its tests, run them, fix what fails, then move on. Keep "
            + "the house rules of section 3 (money in integer cents, dates as YYYY-MM-DD strings, ids as the prefixes of section 7) and the "
            + "errors of section 4 in every later module. When every phase is done, run npm test, check the sample-library outputs of sections "
            + "40 to 47 and 50, export the HTML site and inspect its pages with the preview tool, and only then call complete.";

        public static readonly string[] Criteria =
        [
            "npm test exits with code 0 and reports at least 500 passing tests; the tests are in test/*.test.mjs, use node:test, cover every module of SPEC.md including its worked examples, and do not write inside the project folder.",
            "Every file and export listed in SPEC.md (section 1.3 and the Exports line of each section) exists with exactly the names and signatures given, and behaves as the numbered rules say, including the house rules of section 3 and the error messages of section 4 in every later module.",
            "node bin/toolwick.mjs check on the sample library prints exactly the lines of SPEC.md section 50.2, and report inventory, report members and the labels command of 50.5 print exactly the outputs of sections 50.3 to 50.5.",
            "package.json and the files in library/ are unchanged, and the project uses only modules built into Node.",
        ];

        /// <summary>Limits the run never reaches, so that the spend line changes with every request, as it does under a limited goal.</summary>
        public static readonly GoalBudgets Budgets = new(Tokens: 50_000_000, WallClockMs: 36_000_000, ToolCalls: 5_000, ModelRequests: 2_000);

        private const int Modules = 46;
        private readonly Draws _random = new(seed);
        private readonly List<Func<string>> _queue = [];
        private int _module;
        private int _calls;
        private int _input;

        public KernelBench? Bench { get; set; }

        public ProviderProfile Profile { get; init; } = PrefixBench.Profile;

        /// <summary>The workspace: the spec in one part per module, a package file and the sample library.</summary>
        public void Seed(ScriptedToolHost tools)
        {
            tools.Files["package.json"] = "{\n  \"name\": \"toolwick\",\n  \"type\": \"module\",\n  \"scripts\": { \"test\": \"node --test test/\" }\n}\n";
            for (int module = 1; module <= Modules + 4; module++)
            {
                tools.Files[Spec(module)] = Text(Size(4_000, 16_000), "rule", module);
            }

            tools.Files["library/tools.csv"] = Text(9_000, "tool", 0);
            tools.On("shell", call => ScriptedToolHost.RunAsync(call, Text(Size(600, 5_000), "ok", _calls), exitCode: 0));
        }

        /// <summary>The answer to request <paramref name="step"/>.</summary>
        public List<ModelEvent> Answer(int step, IReadOnlyList<ModelRequest> sent)
        {
            Bench!.Journal.Clock.Advance(TimeSpan.FromSeconds(9 + _random.Next(20)));
            _input = (int)Tokens(OpenAiRequest.Body(sent[^1], Profile).Length);
            if (step == 0)
            {
                string items = string.Join(",", Enumerable.Range(1, Modules + 1).Select(module => $$"""{"text":"P{{1 + (module / 7)}}: src/m{{module:00}}.mjs + test (sec {{module + 3}})"}"""));
                return Calls(Think(900), ("todo", $$"""{"op":"add","items":[{{items}}]}"""));
            }

            if (_queue.Count == 0)
            {
                Queue();
            }

            string next = _queue[0]();
            _queue.RemoveAt(0);
            string tool = next[..next.IndexOf(' ', StringComparison.Ordinal)];
            return Calls(Think(_random.Next(150, 1_400)), (tool, next[(tool.Length + 1)..]));
        }

        /// <summary>The calls of one module's work, in order.</summary>
        private void Queue()
        {
            int module = ++_module;
            string source = $"src/m{module:00}.mjs";
            string test = $"test/m{module:00}.test.mjs";
            _queue.Add(() => $$"""todo {"op":"update","id":"t{{module}}","status":"in_progress"}""");
            _queue.Add(() => $$"""read {"path":"{{Spec(module)}}"}""");
            if (module > 1 && _random.Next(3) == 0)
            {
                int earlier = _random.Next(1, module);
                _queue.Add(() => $$"""read {"path":"src/m{{earlier:00}}.mjs"}""");
            }

            if (_random.Next(4) == 0)
            {
                _queue.Add(() => $$"""read {"path":"{{Spec(module + 1)}}"}""");
            }

            _queue.Add(() => Write(source, Text(Size(2_500, 7_500), "export", module)));
            _queue.Add(() => Write(test, Text(Size(2_000, 6_000), "test", module)));
            _queue.Add(() => $$"""shell {"command":"node --test {{test}}","purpose":"run the module's tests"}""");
            if (_random.Next(2) == 0)
            {
                _queue.Add(() => Write(source, Text(Size(2_500, 7_500), "fixed", module)));
                _queue.Add(() => $$"""shell {"command":"node --test {{test}} --test-reporter=spec","purpose":"run the module's tests again"}""");
            }

            if (module % 4 == 0)
            {
                _queue.Add(() => $$"""shell {"command":"npm test -- --test-concurrency=1 #{{module}}","purpose":"run every test"}""");
            }

            _queue.Add(() => $$"""todo {"op":"update","id":"t{{module}}","status":"done"}""");
        }

        private string Write(string path, string content)
        {
            string expected = Bench!.Tools.Files.TryGetValue(path, out string? now) ? ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(now)) : "absent";
            using var buffer = new MemoryStream();
            using (var writer = new System.Text.Json.Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("path", path);
                writer.WriteString("content", content);
                writer.WriteString("expectedSha256", expected);
                writer.WriteEndObject();
            }

            return "write " + Encoding.UTF8.GetString(buffer.ToArray());
        }

        private List<ModelEvent> Calls(string thinking, params (string Name, string Arguments)[] calls)
        {
            var events = new List<ModelEvent> { new ThinkingDelta(thinking) };
            if (_random.Next(5) == 0)
            {
                events.Add(new TextDelta("Next: " + Text(_random.Next(40, 200), "say", _calls)));
            }

            foreach ((string name, string arguments) in calls)
            {
                string id = string.Create(CultureInfo.InvariantCulture, $"call_{++_calls:0000}");
                events.Add(new ToolCallStart(id, name));
                events.Add(new ToolCallArgsDelta(id, arguments));
                events.Add(new ToolCallEnd(id));
            }

            events.Add(new Usage(Input: _input, Output: 400, CachedInput: _input * 3 / 4));
            events.Add(new Stop(StopReason.ToolUse));
            return events;
        }

        private string Think(int length) => Text(length, "think", _calls);

        private int Size(int least, int most) => _random.Next(least, most);

        private static string Spec(int module) => $"spec/sec{module:00}.md";

        /// <summary>Lines of code-like text, about <paramref name="length"/> characters.</summary>
        private static string Text(int length, string word, int salt)
        {
            var text = new StringBuilder(length + 80);
            for (int line = 1; text.Length < length; line++)
            {
                text.Append(CultureInfo.InvariantCulture, $"{word} {salt}.{line}: const value{line} = compute(\"{word}\", {line * 37 % 101}, {salt}); // rule {line}\n");
            }

            return text.ToString();
        }
    }

    /// <summary>A small deterministic sequence of draws (a 64-bit linear congruential generator): the same on every machine and build.</summary>
    private sealed class Draws(int seed)
    {
        private ulong _state = (ulong)seed * 0x9E3779B97F4A7C15UL;

        /// <summary>A draw from 0 up to, not including, <paramref name="most"/>.</summary>
        public int Next(int most) => Next(0, most);

        /// <summary>A draw from <paramref name="least"/> up to, not including, <paramref name="most"/>.</summary>
        public int Next(int least, int most)
        {
            _state = (_state * 6364136223846793005UL) + 1442695040888963407UL;
            return least + (int)((_state >> 33) % (ulong)(most - least));
        }
    }
}
