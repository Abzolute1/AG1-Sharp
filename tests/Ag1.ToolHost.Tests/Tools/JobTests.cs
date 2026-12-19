using System.Diagnostics;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// The tool host's <c>job</c> (design spec P4.4 contract 15; plan revision 51, J1 to J7), with real processes: a
/// job outlives its start; its output's end and its exit are seen by a later call; stop ends its whole tree; a job
/// the table does not know is lost, not invented; nothing starts in T1 or without the approved binding.
/// </summary>
public sealed class JobTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task A_contained_parallel_build_job_explains_how_to_run_in_one_process()
    {
        ToolRun run = await StartAsync(NewJob(), "dotnet build App.sln");
        JobData data = run.Data<JobData>();
        Assert.Equal("blocked", data.State);
        Assert.Null(data.Pid);
        Assert.Contains("-m:1", data.Tail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_job_outlives_its_start_and_a_later_call_sees_its_output_and_its_exit()
    {
        string job = NewJob();
        ToolRun started = await StartAsync(job, "Write-Output 'first'; Write-Output 'second'; exit 7");
        using (Process process = Process.GetProcessById(started.Data<JobData>().Pid!.Value))
        {
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        JobData data = await UntilExitedAsync(job);
        ToolRun tail = await _bench.RunAsync("job", Call("tail", job, ",\"bytes\":8"));

        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.Committed, "running"), (started.Status, started.Receipt.Effect, started.Data<JobData>().State));
        Assert.Equal((7, "exited"), (data.ExitCode, data.State));
        Assert.Contains("second", data.Tail, StringComparison.Ordinal);
        Assert.Equal("second\r\n", tail.Data<JobData>().Tail);
        Assert.Contains("first", System.Text.Encoding.UTF8.GetString(tail.Streams["output"]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stop_ends_the_whole_tree_of_a_job()
    {
        string job = NewJob();
        ToolRun started = await StartAsync(job, "$child = Start-Process -PassThru -NoNewWindow powershell -ArgumentList '-NoProfile','-Command','Start-Sleep 600'; Write-Output \"child=$($child.Id)\"; Start-Sleep 600");
        int pid = started.Data<JobData>().Pid!.Value;
        int child = await ChildOfAsync(job);

        ToolRun stopped = await _bench.RunAsync("job", Call("stop", job, string.Empty));

        Assert.Equal((ToolStatus.Succeeded, "exited"), (stopped.Status, stopped.Data<JobData>().State));
        Assert.True(Ended(pid));
        Assert.True(Ended(child));
    }

    [Fact]
    public async Task The_owners_stop_ends_the_whole_tree_at_once_and_the_next_status_reports_the_exit()
    {
        // C39: the job.stop event's handling, which nothing answers; the status that records the stop waits for the end.
        string job = NewJob();
        ToolRun started = await StartAsync(job, "$child = Start-Process -PassThru -NoNewWindow powershell -ArgumentList '-NoProfile','-Command','Start-Sleep 600'; Write-Output \"child=$($child.Id)\"; Start-Sleep 600");
        int pid = started.Data<JobData>().Pid!.Value;
        int child = await ChildOfAsync(job);

        Ag1.ToolHost.Tools.JobTool.StopNow(JobId.Parse(job));
        Ag1.ToolHost.Tools.JobTool.StopNow(JobId.Parse(NewJob()));
        JobData status = (await _bench.RunAsync("job", Call("status", job, string.Empty))).Data<JobData>();

        Assert.Equal("exited", status.State);
        Assert.NotNull(status.ExitCode);
        Assert.True(Ended(pid));
        Assert.True(Ended(child));
    }

    /// <summary>Whether the process has ended, waiting a bounded while for the end of one that is being terminated.</summary>
    private static bool Ended(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return process.WaitForExit(10_000);
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    /// <summary>The process id the job's command printed, once it has printed it.</summary>
    private async Task<int> ChildOfAsync(string job)
    {
        for (int attempt = 0; attempt < 100_000; attempt++)
        {
            string tail = (await _bench.RunAsync("job", Call("tail", job, string.Empty))).Data<JobData>().Tail;
            int at = tail.IndexOf("child=", StringComparison.Ordinal);
            if (at >= 0 && tail.IndexOf('\n', at) is int end and > 0)
            {
                return int.Parse(tail.AsSpan(at + 6, end - at - 6).Trim(), System.Globalization.CultureInfo.InvariantCulture);
            }

            await Task.Yield();
        }

        throw new InvalidOperationException("The job never printed its child.");
    }

    [Fact]
    public async Task A_job_the_table_does_not_know_is_lost_and_nothing_starts_unbound_or_in_T1()
    {
        ToolRun lost = await _bench.RunAsync("job", Call("status", NewJob(), string.Empty));
        ToolRun readOnly = await _bench.RunAsync("job", "{\"action\":\"start\",\"command\":\"exit 0\",\"jobId\":\"" + NewJob() + "\"}", ContainmentTier.ReadOnly);
        ToolRun unnamed = await _bench.RunAsync("job", "{\"action\":\"status\"}");

        Assert.Equal((ToolStatus.Succeeded, "lost", EffectCertainty.None), (lost.Status, lost.Data<JobData>().State, lost.Receipt.Effect));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (readOnly.Status, readOnly.ErrorCode));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (unnamed.Status, unnamed.ErrorCode));
    }

    [Fact]
    public async Task A_contained_package_install_job_is_refused_before_a_process_starts()
    {
        string job = NewJob();
        ToolRun refused = await StartAsync(job, "npm install --no-audit");
        ToolRun status = await _bench.RunAsync("job", Call("status", job, string.Empty));

        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolHostFailed.Value, "blocked"), (refused.Status, refused.ErrorCode, refused.Data<JobData>().State));
        Assert.Contains("not started", refused.Data<JobData>().Tail, StringComparison.Ordinal);
        Assert.Contains("Run it with shell", refused.Data<JobData>().Tail, StringComparison.Ordinal);
        Assert.Equal("lost", status.Data<JobData>().State);
    }

    [Fact]
    public async Task A_contained_public_web_fetch_job_is_refused_before_a_process_starts()
    {
        string job = NewJob();
        ToolRun refused = await StartAsync(job, "curl.exe -fsSL https://cdn.example.org/piece.svg -o public/pieces/wP.svg");
        ToolRun status = await _bench.RunAsync("job", Call("status", job, string.Empty));

        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolHostFailed.Value, "blocked"), (refused.Status, refused.ErrorCode, refused.Data<JobData>().State));
        Assert.Contains("not started", refused.Data<JobData>().Tail, StringComparison.Ordinal);
        Assert.Equal("lost", status.Data<JobData>().State);
    }

    [Fact]
    public async Task A_process_termination_job_is_refused_before_a_process_starts()
    {
        string job = NewJob();
        ToolRun refused = await StartAsync(job, "Get-Process node | Stop-Process -Force");
        ToolRun status = await _bench.RunAsync("job", Call("status", job, string.Empty));

        Assert.Equal((ToolStatus.Failed, ErrorCodes.ProcessControlRefused.Value, "blocked", EffectCertainty.None), (refused.Status, refused.ErrorCode, refused.Data<JobData>().State, refused.Receipt.Effect));
        Assert.Contains("job action stop", refused.Data<JobData>().Tail, StringComparison.Ordinal);
        Assert.Equal("lost", status.Data<JobData>().State);
    }

    [Fact]
    public async Task A_start_whose_command_is_not_the_approved_one_starts_nothing()
    {
        string job = NewJob();
        byte[] canonical = Domain.Canonical.CanonicalJson.Canonicalize(System.Text.Encoding.UTF8.GetBytes("{\"action\":\"start\",\"command\":\"exit 0\",\"jobId\":\"" + job + "\"}"));
        var call = new Contracts.Ipc.ToolExecuteBody(
            new OperationId(1), new TicketId(2), "job", Convert.ToBase64String(canonical), Domain.Authority.ActionDigests.ComputeArgsDigest("job", canonical), Domain.Primitives.Sha256Digest.Compute("action"u8), 120_000,
            Domain.Primitives.Sha256Digest.Compute("another command"u8));

        ToolRun refused = await _bench.RunCallAsync(call, ContainmentTier.Write, TestContext.Current.CancellationToken);
        ToolRun status = await _bench.RunAsync("job", Call("status", job, string.Empty));

        Assert.Equal((ToolStatus.Failed, ErrorCodes.TicketDigestMismatch.Value), (refused.Status, refused.ErrorCode));
        Assert.Equal("lost", status.Data<JobData>().State);
    }

    [Fact]
    public async Task A_jobs_whole_output_is_sent_once_with_the_first_call_that_sees_its_exit_and_its_end_after()
    {
        // 2026-12-11: the start of a job's output, where a build names its first error, was never kept.
        string job = NewJob();
        await StartAsync(job, "1..7000 | ForEach-Object { 'line {0:D5} of the job log, nothing to see here at all' -f $_ }; exit 3");

        ToolRun exited = await _bench.RunAsync("job", Call("status", job, string.Empty));
        for (int attempt = 0; exited.Data<JobData>().State is "running" && attempt < 100_000; attempt++)
        {
            await Task.Yield();
            exited = await _bench.RunAsync("job", Call("status", job, string.Empty));
        }

        ToolRun after = await _bench.RunAsync("job", Call("status", job, string.Empty));

        JobData data = exited.Data<JobData>();
        byte[] whole = exited.Streams["output"];
        string text = System.Text.Encoding.UTF8.GetString(whole);
        Assert.Equal((3, (long)whole.Length), (data.ExitCode, data.OutputBytes));
        Assert.True(whole.Length > 300_000, $"{whole.Length} bytes were sent");
        Assert.StartsWith("line 00001 of the job log", text, StringComparison.Ordinal);
        Assert.EndsWith("line 07000 of the job log, nothing to see here at all\r\n", text, StringComparison.Ordinal);
        Assert.Equal(Ag1.ToolHost.Tools.RunningJob.RingBytes, after.Streams["output"].Length);
        Assert.Equal(whole[^Ag1.ToolHost.Tools.RunningJob.RingBytes..], after.Streams["output"]);
    }

    private static string NewJob() => TypedId.Format(new JobId(System.Buffers.Binary.BinaryPrimitives.ReadUInt128LittleEndian(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16))));

    private static string Call(string action, string job, string more) => "{\"action\":\"" + action + "\",\"jobId\":\"" + job + "\"" + more + "}";

    private Task<ToolRun> StartAsync(string job, string command) =>
        _bench.RunAsync("job", "{\"action\":\"start\",\"command\":\"" + System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(command) + "\",\"jobId\":\"" + job + "\"}");

    private async Task<JobData> UntilExitedAsync(string job)
    {
        // The process has exited; what is left is the end of its output, read within moments.
        for (int attempt = 0; attempt < 100_000; attempt++)
        {
            JobData data = (await _bench.RunAsync("job", Call("status", job, string.Empty))).Data<JobData>();
            if (data.State is not "running")
            {
                return data;
            }

            await Task.Yield();
        }

        throw new InvalidOperationException("The job did not end.");
    }
}
