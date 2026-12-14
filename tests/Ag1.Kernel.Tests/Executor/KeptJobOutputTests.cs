using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using Ag1.Tools.Data;
using static Ag1.Kernel.Tests.Executor.KeptOutputTests;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// A background job's output, kept as a command's is (2026-12-11). The tool host keeps a job's whole output up to 64 MiB and sends it
/// with the first call that sees the exit; the Kernel keeps it beside <c>job.exited</c>, and that call's result shows it by its start,
/// its failure lines and its end, to be read and searched in parts. While the job runs, a call shows its end (<c>tail</c>, up to 64 KiB);
/// the whole is readable once it has exited. A longer output keeps its last 64 KiB, and is shown by its end, as before.
/// </summary>
public sealed class KeptJobOutputTests
{
    private const int Pid = 4242;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A job's answers: started; running with the end of what it wrote so far; exited with <paramref name="sent"/> as its output.</summary>
    private static async Task<ToolHostResult> AnswerAsync(ScriptedCall call, int count, byte[] log, byte[] sent)
    {
        string job = JobCallTests.JobOf(System.Text.Encoding.UTF8.GetString(call.Call.ArgsCanonical.Span));
        string end = Encoding.UTF8.GetString(log.AsSpan(log.Length - (8 * 1024)));
        if (count == 1)
        {
            return ScriptedToolHost.Succeeded(call, ToolJson.WriteData(new JobData("start", job, "running", Pid, null, 0, string.Empty)).GetRawText(), EffectCertainty.Committed);
        }

        if (count == 2)
        {
            return ScriptedToolHost.Succeeded(call, ToolJson.WriteData(new JobData("tail", job, "running", Pid, null, log.Length / 2, "line 03499 of the test log\n")).GetRawText());
        }

        for (int seq = 0; seq * ToolOutputChunk.MaxBytes < sent.Length; seq++)
        {
            int at = seq * ToolOutputChunk.MaxBytes;
            await call.Output.WriteAsync(new ToolOutputChunk(ToolStreams.Output, sent.AsMemory(at, Math.Min(ToolOutputChunk.MaxBytes, sent.Length - at)), seq), call.Cancellation);
        }

        return ScriptedToolHost.Succeeded(
            call,
            ToolJson.WriteData(new JobData("status", job, "exited", Pid, 1, log.Length, end)).GetRawText(),
            streams: [new StreamSummary(ToolStreams.Output, sent.Length, Sha256Digest.Compute(sent))]);
    }

    private static async Task<(ReactiveModel Model, KernelBench Bench, SessionActor Session)> RunAsync(byte[] log, byte[] sent, params Func<IReadOnlyList<Contracts.Model.ModelRequest>, IReadOnlyList<Contracts.Model.ModelEvent>>[] after)
    {
        var model = new ReactiveModel(
            [
                _ => Call("job", """{"action":"start","command":"npm test"}"""),
                requests => Call("job", "{\"action\":\"tail\",\"jobId\":\"" + JobCallTests.JobOf(requests) + "\"}"),
                requests => Call("job", "{\"action\":\"status\",\"jobId\":\"" + JobCallTests.JobOf(requests) + "\"}"),
                .. after,
                _ => ModelScript.Say("Done."),
            ]);
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        int calls = 0;
        bench.Tools.On("job", call => new ValueTask<ToolHostResult>(AnswerAsync(call, ++calls, log, sent)));
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Run the tests in the background.", Ct);
        return (model, bench, session);
    }

    [Fact]
    public async Task A_jobs_whole_output_is_shown_by_its_start_failures_and_end_once_it_exits_and_read_and_searched_in_parts()
    {
        byte[] log = TestLog();
        string? id = null;
        (ReactiveModel model, KernelBench bench, SessionActor session) = await RunAsync(
            log,
            log,
            requests =>
            {
                id = Kept(requests[^1].ToolResults()[^1].Content);
                return Call("artifact", "{\"op\":\"search\",\"id\":\"" + id + "\",\"query\":\"" + Needle + "\"}");
            });
        await using (bench)
        {
            // While it runs: its end.
            string running = Inner(model.Requests[2].ToolResults()[^1].Content);
            Assert.Contains("running", running, StringComparison.Ordinal);
            Assert.Contains("line 03499 of the test log", running, StringComparison.Ordinal);

            // Once it has exited: kept whole, shown by its start, failure lines and end.
            string told = Inner(model.Requests[3].ToolResults()[^1].Content);
            Assert.Contains("exited with code 1", told, StringComparison.Ordinal);
            Assert.Contains($"output: {log.Length} bytes; {KeptOutputWords.Ending}\n", told, StringComparison.Ordinal);
            Assert.Contains("\n1| FAILED first_test: expected 2, got 3\n", told, StringComparison.Ordinal);
            Assert.Contains("\n7000| Total tests: 9; passed: 8; failed: 1\n", told, StringComparison.Ordinal);
            Assert.InRange(Encoding.UTF8.GetByteCount(told), 1, Execution.ToolResult.DefaultBudgetBytes);
            Assert.Contains(Needle, model.Requests[4].ToolResults()[^1].Content, StringComparison.Ordinal);

            JobExited exited = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<JobExited>());
            ArtifactRecorded artifact = (await bench.EventsAsync(session.SessionId)).OfType<ArtifactRecorded>().Single(one => one.ArtifactId == exited.OutputArtifact);
            Assert.Equal(id, artifact.ArtifactId.ToString());
            Assert.Equal(log, await Execution.ReceiptStore.ReadAsync(bench.Writer.Blobs, artifact.Sha256, Ct));
        }
    }

    [Fact]
    public async Task A_job_that_wrote_more_than_is_kept_whole_is_shown_by_its_end_and_its_last_64_KiB_are_kept()
    {
        byte[] log = TestLog();
        byte[] end = log[^(64 * 1024)..];
        (ReactiveModel model, KernelBench bench, _) = await RunAsync(log, end);
        await using (bench)
        {
            string told = Inner(model.Requests[3].ToolResults()[^1].Content);
            Assert.Contains($"output: {log.Length} bytes; only the end is shown\n", told, StringComparison.Ordinal);
            Assert.DoesNotContain(KeptOutputWords.Ending, told, StringComparison.Ordinal);
            Assert.Contains("Total tests: 9; passed: 8; failed: 1\n", told, StringComparison.Ordinal);
        }
    }
}
