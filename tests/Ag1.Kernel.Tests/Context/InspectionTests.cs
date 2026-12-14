using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// The tail's inspection table (design spec §7.12.1 region 3, P4.4 contract 7, AC-4.27; plan revision 38, R9 and S6):
/// the files read so far, by <c>read</c> and by <c>source_context</c>, the latest 32, newest first, each current, stale,
/// missing or unchecked as one contained check found it before this request; the check covers memory's files in the
/// same operation, one per request, and history never changes because of it.
/// </summary>
public sealed class InspectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_file_read_is_current_until_it_changes_then_stale_then_missing_and_unchecked_when_no_check_answers()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("r1", "read", """{"path":"README.md"}""")),
            ModelScript.Say("Read."),
            ModelScript.Say("Changed."),
            ModelScript.Say("Gone."),
            ModelScript.Say("Unchecked."));
        bench.ShowEveryTool();
        bench.Tools.Files["README.md"] = "# Tally\n";
        string sha = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("# Tally\n"))[..12];
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("read it", Ct);
        Assert.Equal($"README.md current (as read: sha256:{sha})", Inspection(bench.Model.Requests[^1]));
        Assert.DoesNotContain("<inspection>", Tail(bench.Model.Requests[0]), StringComparison.Ordinal);

        bench.Tools.Files["README.md"] = "# Tally, changed\n";
        await session.PromptAsync("now?", Ct);
        Assert.Equal($"README.md stale (as read: sha256:{sha})", Inspection(bench.Model.Requests[^1]));

        bench.Tools.Files.Remove("README.md");
        await session.PromptAsync("and now?", Ct);
        Assert.Equal($"README.md missing (as read: sha256:{sha})", Inspection(bench.Model.Requests[^1]));

        bench.Tools.On("digest", call => ValueTask.FromResult(ScriptedToolHost.Failed(call, ErrorCodes.PathIoFailed, "The disk is gone.")));
        await session.PromptAsync("and now?", Ct);
        Assert.Equal($"README.md unchecked (as read: sha256:{sha})", Inspection(bench.Model.Requests[^1]));

        // The history the model saw is the same bytes every time: only the tail says what changed.
        string first = bench.Model.Requests[1].Messages.OfType<ToolResultMessage>().Single().Content;
        Assert.Equal(first, bench.Model.Requests[^1].Messages.OfType<ToolResultMessage>().Single().Content);
    }

    [Fact]
    public async Task The_table_holds_the_latest_32_files_newest_first_with_each_capsule_excerpts_file()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call([.. Enumerable.Range(1, 33).Select(static n => (string.Create(CultureInfo.InvariantCulture, $"r{n}"), "read", $$"""{"path":"f{{n}}.txt"}"""))]),
            ModelScript.Call(("s1", "source_context", """{"excerpts":[{"path":"cap.cs","start":1,"end":1}]}""")),
            ModelScript.Say("Read them all."));
        bench.ShowEveryTool();
        for (int n = 1; n <= 33; n++)
        {
            bench.Tools.Files[string.Create(CultureInfo.InvariantCulture, $"f{n}.txt")] = string.Create(CultureInfo.InvariantCulture, $"file {n}\n");
        }

        bench.Tools.Files["cap.cs"] = "class Cap;";
        string cap = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("class Cap;"));
        bench.Tools.On("source_context", call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, $$"""{"excerpts":[{"path":"cap.cs","status":"current","file":"file:cap.cs@sha256:{{cap}}","lines":"1-1","text":"class Cap;","truncated":false}],"chars":10}""")));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("read", Ct);

        string[] rows = Inspection(bench.Model.Requests[^1]).Split('\n');
        Assert.Equal(32, rows.Length);
        Assert.StartsWith("cap.cs current", rows[0], StringComparison.Ordinal);
        Assert.StartsWith("f33.txt current", rows[1], StringComparison.Ordinal);
        Assert.StartsWith("f3.txt current", rows[^1], StringComparison.Ordinal);
        Assert.DoesNotContain(rows, static row => row.StartsWith("f2.txt", StringComparison.Ordinal) || row.StartsWith("f1.txt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task One_contained_check_per_request_covers_the_files_read_and_memory_s_files()
    {
        string notes = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("notes"));
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("m1", "memory", $$"""{"op":"add","scope":"workspace","kind":"fact","text":"Notes say notes.","sources":["file:notes.txt@sha256:{{notes}}"]}""")),
            ModelScript.Call(("r1", "read", """{"path":"README.md"}""")),
            ModelScript.Say("Both."));
        bench.ShowEveryTool();
        bench.Tools.Files["notes.txt"] = "notes";
        bench.Tools.Files["README.md"] = "# Tally\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("remember and read", Ct);

        // The requests after the memory write each made one check; the last checked both files in it.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(2, events.OfType<OpProposed>().Count(static proposed => string.Equals(proposed.Kind, KernelTools.FreshnessKind, StringComparison.Ordinal)));
        ToolHostCallPaths last = new(bench.Tools.Calls.Last(static call => string.Equals(call.Tool, "digest", StringComparison.Ordinal)).ArgsCanonical);
        Assert.Equal(["notes.txt", "README.md"], last.Paths, StringComparer.Ordinal);
        Assert.Contains("README.md current", Inspection(bench.Model.Requests[^1]), StringComparison.Ordinal);
    }

    private static string Tail(ModelRequest request) => request.Messages.OfType<TailMessage>().Last().Text;

    private static string Inspection(ModelRequest request)
    {
        string tail = Tail(request);
        int start = tail.IndexOf("<inspection>\n", StringComparison.Ordinal) + "<inspection>\n".Length;
        return tail[start..tail.IndexOf("\n</inspection>", StringComparison.Ordinal)];
    }

    /// <summary>The paths a <c>digest</c> call was asked about.</summary>
    private sealed class ToolHostCallPaths
    {
        public ToolHostCallPaths(ReadOnlyMemory<byte> arguments)
        {
            using JsonDocument parsed = JsonDocument.Parse(arguments);
            Paths = [.. parsed.RootElement.GetProperty("paths").EnumerateArray().Select(static path => path.GetString()!)];
        }

        public IReadOnlyList<string> Paths { get; }
    }
}
