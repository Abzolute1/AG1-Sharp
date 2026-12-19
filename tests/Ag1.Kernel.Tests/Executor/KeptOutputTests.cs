using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using Ag1.Tools.Data;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// A command's long output never makes the model run it again (2026-12-11; long run 6: 50 of 144 debugging test runs repeated the
/// run before only to see another part of its output). An output too long for its result is kept whole as an artifact in the batch of
/// its outcome, and the result shows it as a large result is shown: its size in bytes and lines, its start, its failure lines, its
/// end, and the one call that reads any part. The words come from the journal alone and are the same on every rebuild.
/// </summary>
public sealed class KeptOutputTests
{
    internal const string Shell = """{"command":"npm test"}""";
    private const int Lines = 7_000;
    internal const string Needle = "needle-5555";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A test log of some 300 KB: its first failure on line 1, a word to find on line 5555, its totals on the last line.</summary>
    internal static byte[] TestLog()
    {
        var text = new StringBuilder("FAILED first_test: expected 2, got 3\n");
        for (int line = 2; line < Lines; line++)
        {
            text.Append(CultureInfo.InvariantCulture, $"line {line:D5} of the test log, nothing to see here at all{(line == 5555 ? " " + Needle : string.Empty)}\n");
        }

        return Encoding.UTF8.GetBytes(text.Append("Total tests: 9; passed: 8; failed: 1\n").ToString());
    }

    /// <summary>A shell call that writes <paramref name="output"/> and exits with <paramref name="exitCode"/>, as ShellRun reports it.</summary>
    internal static void Writes(KernelBench bench, byte[] output, int exitCode = 3, string tool = "shell", string? end = null, bool truncated = false) => bench.Tools.On(tool, async call =>
    {
        for (int seq = 0; seq * ToolOutputChunk.MaxBytes < output.Length; seq++)
        {
            int at = seq * ToolOutputChunk.MaxBytes;
            await call.Output.WriteAsync(new ToolOutputChunk(ToolStreams.Output, output.AsMemory(at, Math.Min(ToolOutputChunk.MaxBytes, output.Length - at)), seq), call.Cancellation);
        }

        Sha256Digest digest = Sha256Digest.Compute(output);
        byte[] written = truncated ? [.. output, .. "beyond the cutoff\n"u8] : output;
        string tail = end ?? Encoding.UTF8.GetString(written.AsSpan(Math.Max(0, written.Length - (64 * 1024))));
        var data = new ShellData("powershell", truncated ? null : exitCode, TimedOut: false, OutputLimit: truncated, written.Length, Hex(Sha256Digest.Compute(written)), tail);
        var summary = new StreamSummary(ToolStreams.Output, output.Length, digest);
        if (truncated)
        {
            var error = new ToolFailure(ErrorCodes.ToolOutputLimit.Value, ErrorCodes.ToolOutputLimit.Class, "The command exceeded its output limit.");
            var receipt = new ToolReceipt(tool, Domain.StateMachines.EffectCertainty.Committed, error, null, [summary], ToolJson.WriteData(data));
            return ScriptedToolHost.Result(ToolStatus.OutputLimit, receipt);
        }

        return ScriptedToolHost.Succeeded(call, ToolJson.WriteData(data).GetRawText(), Domain.StateMachines.EffectCertainty.Committed, streams: [summary]);
    });

    internal static async Task<KernelBench> BenchAsync(ReactiveModel model, byte[] output)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        Writes(bench, output);
        return bench;
    }

    /// <summary>The artifact the result names, from its line <c>artifact: art_...</c>.</summary>
    internal static string Kept(string told)
    {
        int at = told.IndexOf("\nartifact: ", StringComparison.Ordinal);
        Assert.True(at >= 0, "the result names no artifact: " + told);
        int start = at + "\nartifact: ".Length;
        return told[start..told.IndexOf('\n', start)];
    }

    /// <summary>The text of a result inside its envelope.</summary>
    internal static string Inner(string content) => EnvelopeText.Inner(content) ?? throw new InvalidOperationException("not an envelope: " + content);

    internal static bool WellFormed(string text)
    {
        for (int index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]) ? index + 1 == text.Length || !char.IsLowSurrogate(text[++index]) : char.IsLowSurrogate(text[index]))
            {
                return false;
            }
        }

        return !text.Contains('�', StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_command_that_writes_300_KB_ends_with_its_exit_code_and_every_byte_is_kept_and_read_back_by_lines_and_by_search()
    {
        byte[] log = TestLog();
        string? id = null;
        var model = new ReactiveModel(
            _ => Call("shell", Shell),
            requests =>
            {
                id = Kept(requests[^1].ToolResults()[^1].Content);
                return Call("artifact", "{\"op\":\"read\",\"id\":\"" + id + "\",\"lines\":\"200-260\"}");
            },
            _ => Call("artifact", "{\"op\":\"search\",\"id\":\"" + id + "\",\"query\":\"" + Needle + "\"}"),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model, log);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Run the tests.", Ct);

        // The result: how the command ended, its size, its first failure, its totals, and the call that reads the rest.
        ToolResultMessage result = model.Requests[1].ToolResults()[^1];
        string told = Inner(result.Content);
        Assert.True(result.IsError);
        Assert.StartsWith("exit code: 3\n", told, StringComparison.Ordinal);
        Assert.Contains($"output: {log.Length} bytes, sha256 {Hex(Sha256Digest.Compute(log))}; {KeptOutputWords.Ending}\n{ShapedText.Header}\n", told, StringComparison.Ordinal);
        Assert.Contains($"size: {log.Length} bytes in {Lines} lines\n", told, StringComparison.Ordinal);
        Assert.Contains("\n1| FAILED first_test: expected 2, got 3\n", told, StringComparison.Ordinal);
        Assert.Contains($"\n{Lines}| Total tests: 9; passed: 8; failed: 1\n", told, StringComparison.Ordinal);
        Assert.Contains($"artifact with op read, id {id} and lines \"", told, StringComparison.Ordinal);
        Assert.True(Encoding.UTF8.GetByteCount(told) < ArrivalRule.Threshold("shell"), "the result is shaped again on arrival");

        // Kept whole, as an output of the operation in the batch of its outcome.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        int settled = events.ToList().IndexOf(events.OfType<OpSucceeded>().First());
        ArtifactRecorded artifact = Assert.IsType<ArtifactRecorded>(events[settled + 1]);
        Assert.Equal((ArtifactKind.Output, "shell", ToolStreams.Output, (long)log.Length, id), (artifact.Kind, artifact.Tool, artifact.Selector, artifact.Bytes, artifact.ArtifactId.ToString()));
        Assert.Equal(log, await ReceiptStore.ReadAsync(bench.Writer.Blobs, artifact.Sha256, Ct));

        // Lines 200 to 260, and the word on line 5555, without running anything again.
        string lines = Inner(model.Requests[2].ToolResults()[^1].Content);
        Assert.Contains("\n200| line 00200 of the test log", lines, StringComparison.Ordinal);
        Assert.Contains("\n260| line 00260 of the test log", lines, StringComparison.Ordinal);
        Assert.DoesNotContain("261| ", lines, StringComparison.Ordinal);
        Assert.Contains(Needle, Inner(model.Requests[3].ToolResults()[^1].Content), StringComparison.Ordinal);
        Assert.Single(bench.Tools.Calls);
        Assert.True(bench.Journal.Verify().IsValid);
    }

    [Theory]
    [InlineData("shell")]
    [InlineData("check")]
    public async Task A_saved_prefix_is_readable_but_never_described_as_the_whole_output(string tool)
    {
        byte[] log = TestLog();
        bool check = string.Equals(tool, "check", StringComparison.Ordinal);
        var model = new ReactiveModel(
            _ => Call(tool, check ? """{"kind":"test"}""" : Shell),
            requests => Call("artifact", "{\"op\":\"read\",\"id\":\"" + Kept(requests[^1].ToolResults()[^1].Content) + "\",\"lines\":\"1-2\"}"),
            _ => ModelScript.Say("Only the start was saved."));
        await using KernelBench bench = await BenchAsync(model, log);
        if (check)
        {
            bench.ShowEveryTool();
            Configure(bench, model, "dotnet.exe");
            bench.Tools.Files["App.sln"] = string.Empty;
        }

        Writes(bench, log, tool: tool, truncated: true);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Run it.", Ct);

        ToolResultMessage result = model.Requests[1].ToolResults()[^1];
        string told = Inner(result.Content);
        Assert.True(result.IsError);
        Assert.DoesNotContain(KeptOutputWords.Ending, told, StringComparison.Ordinal);
        Assert.DoesNotContain(ShapedText.Header, told, StringComparison.Ordinal);
        Assert.Contains("only the start was saved", told, StringComparison.Ordinal);
        Assert.Contains($"size: {log.Length} bytes in {Lines} lines", told, StringComparison.Ordinal);
        Assert.True(KeptOutput.Shows(told));
        Assert.Contains("1| FAILED first_test", model.Requests[2].ToolResults()[^1].Content, StringComparison.Ordinal);
        if (check)
        {
            VerificationRecorded verification = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<VerificationRecorded>());
            Assert.Equal(VerificationStatus.Inconclusive, verification.Status);
            Assert.Null(verification.Results);
        }

        Assert.True(bench.Journal.Verify().IsValid);
    }

    [Fact]
    public async Task A_check_whose_output_is_longer_than_the_end_its_receipt_keeps_is_shown_from_its_output_artifact()
    {
        byte[] log = TestLog();
        var model = new ReactiveModel(_ => Call("check", """{"kind":"test","verifier":"node"}"""), _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "npm.cmd");
        bench.Tools.Environment = bench.Tools.Environment with { Interpreters = [.. bench.Tools.Environment.Interpreters, ScriptedToolHost.Pinned("cmd", "C:/Windows/System32/cmd.exe")] };
        bench.Tools.Files["package.json"] = """{"name":"calc","scripts":{"test":"node --test"}}""";
        Writes(bench, log, tool: "check");
        SessionActor session = await bench.StartSessionAsync();

        // A check is offered inside a goal.
        await session.StartGoalAsync(new Ag1.Kernel.Goals.GoalSpec("Run the tests", [], Contracts.Events.GoalMode.Direct), Ct);

        // The receipt line names the output artifact; the same artifact is shown by its start, failure lines and end.
        string told = Inner(model.Requests[1].ToolResults()[^1].Content);
        Assert.StartsWith("receipt ", told, StringComparison.Ordinal);
        Assert.Contains($"; output {Kept(told)}", told, StringComparison.Ordinal);
        Assert.Contains($"; {KeptOutputWords.Ending}\n", told, StringComparison.Ordinal);
        Assert.Contains("\n1| FAILED first_test: expected 2, got 3\n", told, StringComparison.Ordinal);
        Assert.Contains($"\n{Lines}| Total tests: 9; passed: 8; failed: 1\n", told, StringComparison.Ordinal);
        Assert.DoesNotContain("line 03500 of the test log", told, StringComparison.Ordinal);
        Assert.True(bench.Journal.Verify().IsValid);
    }

    [Fact]
    public async Task An_output_that_fits_its_result_is_shown_as_before_and_keeps_no_artifact()
    {
        byte[] output = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, 400).Select(static line => string.Create(CultureInfo.InvariantCulture, $"line {line:D4} of a short log\n"))));
        var model = new ReactiveModel(_ => Call("shell", Shell), _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model, output);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Run it.", Ct);

        string told = model.Requests[1].ToolResults()[^1].Content;
        Assert.True(output.Length is > 8 * 1024 and <= (int)(ToolResult.DefaultBudgetBytes - KeptOutput.HeaderReserveBytes));
        Assert.DoesNotContain(KeptOutputWords.Ending, told, StringComparison.Ordinal);
        Assert.DoesNotContain(await bench.EventsAsync(session.SessionId), static one => one is ArtifactRecorded { Kind: ArtifactKind.Output });
        ArtifactRecorded result = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<ArtifactRecorded>(), static one => one.Kind == ArtifactKind.Result);
        Assert.Contains("line 0001 of a short log\nline 0002", Encoding.UTF8.GetString(await ReceiptStore.ReadAsync(bench.Writer.Blobs, result.Sha256, Ct)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Its_start_and_its_end_are_cut_between_characters_never_inside_one(bool oneLine)
    {
        // Lines longer than a shown line, of two-, three- and four-byte characters; or one line of 400 KB of them.
        string piece = "äöü€😀";
        string text = oneLine
            ? string.Concat(Enumerable.Repeat(piece, 60_000))
            : string.Concat(Enumerable.Range(0, 2_000).Select(line => string.Concat(Enumerable.Repeat(piece, 30 + (line % 7))) + "\n"));
        byte[] output = Encoding.UTF8.GetBytes(text);
        var model = new ReactiveModel(_ => Call("shell", Shell), _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model, output);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Run it.", Ct);

        string told = Inner(model.Requests[1].ToolResults()[^1].Content);
        Assert.Contains(KeptOutputWords.Ending, told, StringComparison.Ordinal);
        Assert.True(WellFormed(told), "a character was cut in two: " + told);
        Assert.Contains(oneLine ? "\nstart:\näöü€😀" : "\n1| äöü€😀", told, StringComparison.Ordinal);
        Assert.Contains(oneLine ? "€😀\nTo read any part" : "\n2000| äöü€😀", told, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_kept_output_is_read_and_searched_after_the_Host_restarts_and_the_rebuilt_history_shows_the_result_as_it_was_sent()
    {
        byte[] log = TestLog();
        var before = new ReactiveModel(_ => Call("shell", Shell), _ => ModelScript.Say("The tests failed."));
        await using KernelBench bench = await BenchAsync(before, log);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Run the tests.", Ct);
        string sent = before.Requests[1].ToolResults()[^1].Content;
        string id = Kept(sent);

        await bench.CrashAndRestartAsync();
        var after = new ReactiveModel(
            _ => Call("artifact", "{\"op\":\"read\",\"id\":\"" + id + "\",\"lines\":\"1-3\"}"),
            _ => Call("artifact", "{\"op\":\"search\",\"id\":\"" + id + "\",\"query\":\"" + Needle + "\"}"),
            _ => ModelScript.Say("Line 1 is the failure."));
        bench.ModelOverride = after;
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("What failed first?", Ct);

        Assert.Equal(sent, after.Requests[0].ToolResults().Single().Content);
        Assert.Contains("\n1| FAILED first_test: expected 2, got 3\n", after.Requests[1].ToolResults()[^1].Content, StringComparison.Ordinal);
        Assert.False(after.Requests[1].ToolResults()[^1].IsError);
        Assert.Contains("line 05555 of the test log, nothing to see here at all " + Needle, after.Requests[2].ToolResults()[^1].Content, StringComparison.Ordinal);
        Assert.True(bench.Journal.Verify().IsValid);
    }

    [Fact]
    public async Task Every_request_is_put_together_again_from_the_journal_with_the_same_bytes()
    {
        byte[] log = TestLog();
        var model = new ReactiveModel(_ => Call("shell", Shell), _ => Call("shell", Shell), _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model, log);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Run the tests twice.", Ct);

        // Two runs of the same command, two artifacts, the same words around each id.
        IReadOnlyList<ReplayedRequest> first = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, session.SessionId, Ct);
        IReadOnlyList<ReplayedRequest> second = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, session.SessionId, Ct);
        Assert.Equal(model.Requests.Count, first.Count);
        for (int index = 0; index < first.Count; index++)
        {
            Assert.Empty(RequestBytes.Differences(model.Requests[index], first[index].Request!));
            Assert.Empty(RequestBytes.Differences(first[index].Request!, second[index].Request!));
        }

        string one = Inner(model.Requests[2].ToolResults()[0].Content);
        string two = Inner(model.Requests[2].ToolResults()[1].Content);
        Assert.NotEqual(Kept(one), Kept(two), StringComparer.Ordinal);
        Assert.Equal(one.Replace(Kept(one), "art", StringComparison.Ordinal), two.Replace(Kept(two), "art", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_Host_that_dies_after_the_outcome_is_journaled_tells_the_model_the_same_words_after_the_restart()
    {
        byte[] log = TestLog();

        // Once: nothing goes wrong.
        var clean = new ReactiveModel(_ => Call("shell", Shell), _ => ModelScript.Say("Done."));
        string expected;
        await using (KernelBench bench = await BenchAsync(clean, log))
        {
            SessionActor session = await bench.StartSessionAsync();
            await session.PromptAsync("Run the tests.", Ct);
            expected = Inner(clean.Requests[1].ToolResults()[^1].Content);
        }

        // Again: the disk dies right after the batch that settled the command and kept its output, before the result is written.
        var dying = new ReactiveModel(_ => Call("shell", Shell), _ => ModelScript.Say("Done."));
        await using KernelBench again = await BenchAsync(dying, log);
        bool dead = false;
        again.WrapWriter = writer => new DyingWriter(writer, () => dead, batch => dead |= batch.Events.Any(static one => string.Equals(one.Type, EventTypes.ArtifactRecorded, StringComparison.Ordinal)));
        SessionActor first = await again.StartSessionAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => first.PromptAsync("Run the tests.", Ct));
        Assert.True(dead);

        again.WrapWriter = static writer => writer;
        await again.CrashAndRestartAsync();
        var recovered = new ReactiveModel(_ => ModelScript.Say("I saw the result."));
        again.ModelOverride = recovered;
        SessionActor reopened = await again.OpenSessionAsync(first.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("What happened?", Ct);

        // Worded from the journal at recovery: the same words, the same artifact, the command run once.
        Assert.Equal(expected, Inner(recovered.Requests[0].ToolResults().Single().Content));
        Assert.Single(again.Tools.Calls);
        Assert.True(again.Journal.Verify().IsValid);
    }

    [Fact]
    public void A_session_reads_back_its_newest_256_MiB_of_kept_output_and_is_told_plainly_when_an_older_one_was_dropped()
    {
        var shelf = new ArtifactShelf();
        var ids = new Ag1.Testing.SequentialIdSource();
        ArtifactRecorded Output(string tool, long bytes)
        {
            var artifact = new ArtifactRecorded(ArtifactId.New(ids), ArtifactKind.Output, Sha256Digest.Compute(Encoding.UTF8.GetBytes(tool + bytes)), bytes, tool, OperationId.New(ids), Selector: ToolStreams.Output);
            shelf.Apply(artifact, DateTimeOffset.UnixEpoch);
            return artifact;
        }

        ArtifactRecorded oldest = Output("shell", 64L * 1024 * 1024);
        ArtifactRecorded job = Output("job", 64L * 1024 * 1024);
        // With the three newer, the check's output makes exactly 256 MiB, and is kept; a job's whole output counts as a command's.
        ArtifactRecorded check = Output("check", 64L * 1024 * 1024);
        ArtifactRecorded[] newer = [Output("shell", 64L * 1024 * 1024), Output("shell", 64L * 1024 * 1024), Output("shell", 64L * 1024 * 1024)];

        Assert.Equal([job.ArtifactId, oldest.ArtifactId], KeptOutput.DroppedOf(shelf).Select(static artifact => artifact.ArtifactId));
        Assert.True(KeptOutput.Dropped(shelf, oldest));
        Assert.True(KeptOutput.Dropped(shelf, job));
        Assert.False(KeptOutput.Dropped(shelf, check));
        Assert.All(newer, kept => Assert.False(KeptOutput.Dropped(shelf, kept)));
        Assert.Equal(
            $"Artifact {oldest.ArtifactId} held the output of a shell call, 67108864 bytes. It was dropped to keep room: a session keeps the newest 256 MiB of long command output readable. Run the command again if you need its output.",
            KeptOutput.DroppedWords(oldest));
    }

    /// <summary>A journal writer whose disk dies once <paramref name="dead"/> says so: every append from then on fails and commits nothing.</summary>
    internal sealed class DyingWriter(IJournalWriter inner, Func<bool> dead, Action<AppendBatch> committed) : IJournalWriter
    {
        public Epoch Epoch => inner.Epoch;

        public async ValueTask<AppendReceipt> AppendAsync(AppendBatch batch, CancellationToken cancellationToken)
        {
            if (dead())
            {
                throw new IOException("The journal's disk failed.");
            }

            AppendReceipt receipt = await inner.AppendAsync(batch, cancellationToken);
            committed(batch);
            return receipt;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
