using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Support;

/// <summary>The scripted work: deterministic from its seed.</summary>
internal sealed class PrefixWorkload(int seed)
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
        _input = (int)PrefixBench.Tokens(OpenAiRequest.Body(sent[^1], Profile).Length);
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
