using System.Text.RegularExpressions;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// <c>job</c> in the Kernel (design spec P4.4 contract 15; plan revision 51, J1 to J6): a start's intent is in the
/// journal before the call leaves, with the binding's digest; its process id comes with the outcome; the first call
/// that sees the exit records it, with the end of the output as an artifact; Standard and locked-down actions run in
/// T2 while Full access uses T4; a job the session did not start is refused before anything runs.
/// </summary>
public sealed partial class JobCallTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(SessionMode.Autonomous, ContainmentTier.Write)]
    [InlineData(SessionMode.FullAccess, ContainmentTier.HostControl)]
    public async Task A_start_is_intended_before_it_leaves_and_its_exit_is_recorded_with_its_output_by_the_next_status(SessionMode mode, ContainmentTier expectedTier)
    {
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"npm run build"}"""),
            requests => Call("job", "{\"action\":\"status\",\"jobId\":\"" + JobOf(requests) + "\"}"),
            requests => Call("job", "{\"action\":\"status\",\"jobId\":\"" + JobOf(requests) + "\"}"),
            _ => ModelScript.Say("Built."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [.. bench.Tools.Environment.Tiers.Union([ContainmentTier.HostControl])] };
        await bench.SetModeAsync(mode);
        bool intendedFirst = false;
        SessionActor session = await bench.StartSessionAsync();
        bench.Tools.BeforeExecute = async call =>
        {
            if (call.Tool is "job" && call.ArgsCanonical.Span.IndexOf("\"start\""u8) >= 0)
            {
                intendedFirst = (await bench.EventsAsync(session.SessionId)).OfType<JobIntent>().Any(intent => intent.OperationId == call.OperationId && intent.CommandDigest == call.CommandDigest);
            }
        };
        int statuses = 0;
        bench.Tools.On("job", call => new ValueTask<ToolHostResult>(AnswerAsync(call, ++statuses)));

        await session.PromptAsync("build it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        JobIntent intent = Assert.Single(events.OfType<JobIntent>());
        Assert.True(intendedFirst);
        Assert.Equal(new JobRunning(intent.JobId, 4242), Assert.Single(events.OfType<JobRunning>()));
        JobExited exited = Assert.Single(events.OfType<JobExited>());
        Assert.Equal((intent.JobId, 2), (exited.JobId, exited.ExitCode));
        ArtifactRecorded artifact = events.OfType<ArtifactRecorded>().Single(recorded => recorded.ArtifactId == exited.OutputArtifact);
        Assert.Equal((ArtifactKind.Output, Sha256Digest.Compute("error: it broke\n"u8)), (artifact.Kind, artifact.Sha256));
        Assert.All(bench.Tools.ToolCalls.Where(static call => call.Tool is "job"), call => Assert.Equal(expectedTier, call.Tier));
        Assert.Empty(bench.Presenter.Shown);
        Assert.Contains("exited with code 2", Result(model, 3), StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_full_access_a_background_local_tool_starts_once_with_the_owners_non_elevated_rights()
    {
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"& 'C:\\Users\\you\\Tools\\Ghidra\\ghidra_12.2_PUBLIC_20261016\\ghidraRun.bat' 'sample.bin'"}"""),
            _ => ModelScript.Say("Started."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [.. bench.Tools.Environment.Tiers.Union([ContainmentTier.HostControl])] };
        await bench.SetModeAsync(SessionMode.FullAccess);
        bench.Tools.On("job", call => new ValueTask<ToolHostResult>(AnswerAsync(call, 1)));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Open the sample in Ghidra", Ct);

        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal([ContainmentTier.HostControl], bench.Tools.ToolCalls.Where(static call => call.Tool is "job").Select(static call => call.Tier));
    }

    [Fact]
    public async Task After_a_restart_a_live_job_is_unknown_and_nothing_is_signalled()
    {
        // AC-4.18: recovery marks the job Unknown in the journal; it sends nothing to any process.
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"npm run build"}"""),
            _ => ModelScript.Say("Started."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();
        bench.Tools.On("job", call => new ValueTask<ToolHostResult>(AnswerAsync(call, 1)));
        await session.PromptAsync("build it", Ct);
        int before = bench.Tools.ToolCalls.Count;

        await bench.CrashAndRestartAsync();
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(Assert.Single(events.OfType<JobIntent>()).JobId, Assert.Single(events.OfType<JobUnknown>()).JobId);
        Assert.Equal(before, bench.Tools.ToolCalls.Count);
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => call.Tool is "job" && call.ArgsCanonical.Span.IndexOf("\"stop\""u8) >= 0);
    }

    [Fact]
    public async Task A_job_the_session_did_not_start_is_refused_before_anything_runs()
    {
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"stop","jobId":"job_0123456789abcdef0123456789abcdef"}"""),
            _ => ModelScript.Say("No such job."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("stop it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Contains(events.OfType<OpFailed>(), static failed => string.Equals(failed.ErrorCode, ErrorCodes.ToolArgumentsInvalid.Value, StringComparison.Ordinal));
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => call.Tool is "job");
        Assert.Contains("started no job of that id", Result(model, 1), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_start_in_a_session_without_its_shell_is_refused_before_anything_runs()
    {
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"Start-Sleep 600"}"""),
            _ => ModelScript.Say("No shell."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Environment = new([ContainmentTier.ReadOnly, ContainmentTier.Write], []);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("start it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<JobIntent>());
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => call.Tool is "job");
        Assert.Contains("is not available in this session", Result(model, 1), StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_interactive_mode_only_a_start_is_asked_and_a_twenty_first_live_job_is_refused_before_it_runs()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int start = 0; start < 21; start++)
        {
            steps.Add(static _ => Call("job", """{"action":"start","command":"Start-Sleep 600"}"""));
        }

        steps.Add(requests => Call("job", "{\"action\":\"status\",\"jobId\":\"" + JobPattern().Match(requests[^2].Messages.OfType<ToolResultMessage>().Last().Content).Value + "\"}"));
        steps.Add(static _ => ModelScript.Say("Enough."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        for (int start = 0; start < 20; start++)
        {
            bench.Presenter.Approve();
        }

        int pid = 1000;
        bench.Tools.On("job", call =>
        {
            string job = JobPattern().Match(System.Text.Encoding.UTF8.GetString(call.Call.ArgsCanonical.Span)).Value;
            string action = call.Call.ArgsCanonical.Span.IndexOf("\"start\""u8) >= 0 ? "start" : "status";
            return ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{\"action\":\"" + action + "\",\"jobId\":\"" + job + "\",\"state\":\"running\",\"pid\":" + (++pid).ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"outputBytes\":0,\"tail\":\"\"}", EffectCertainty.Committed));
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("start them", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(20, events.OfType<JobRunning>().Count());
        Assert.Equal(20, bench.Presenter.Shown.Count);
        Assert.Contains(events.OfType<OpFailed>(), static failed => string.Equals(failed.ErrorCode, ErrorCodes.JobLimitReached.Value, StringComparison.Ordinal));
        Assert.Equal(21, bench.Tools.ToolCalls.Count(static call => call.Tool is "job"));
    }

    [Fact]
    public async Task A_running_job_the_tool_host_no_longer_knows_is_marked_unknown_so_it_is_no_longer_live()
    {
        // 2026-12-12: the tool host that ran it was replaced, which ends its containment; the new one answers "lost". Before, the job
        // stayed live until the Host restarted, and held the goal's complete all that time.
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"npm run watch"}"""),
            requests => Call("job", "{\"action\":\"status\",\"jobId\":\"" + JobOf(requests) + "\"}"),
            _ => ModelScript.Say("Gone."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();
        int calls = 0;
        bench.Tools.On("job", call => new ValueTask<ToolHostResult>(++calls == 1
            ? AnswerAsync(call, 1)
            : Task.FromResult(ScriptedToolHost.Succeeded(call, "{\"action\":\"status\",\"jobId\":\"" + JobOf(System.Text.Encoding.UTF8.GetString(call.Call.ArgsCanonical.Span)) + "\",\"state\":\"lost\",\"outputBytes\":0,\"tail\":\"\"}"))));

        await session.PromptAsync("watch it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        JobIntent intent = Assert.Single(events.OfType<JobIntent>());
        Assert.Single(events.OfType<JobRunning>());
        Assert.Equal(intent.JobId, Assert.Single(events.OfType<JobUnknown>()).JobId);
        Assert.Equal((0, false), (session.Record.Jobs.Live, session.Record.Jobs.IsLive(intent.JobId)));
    }

    [Fact]
    public void A_replay_of_an_intent_then_a_failed_start_with_no_effect_leaves_the_job_ended_and_one_with_an_unknown_effect_live()
    {
        var record = new SessionRecord(new SessionId(1));
        Sha256Digest digest = Sha256Digest.Compute("job"u8);
        var refused = new OperationId(1);
        var unsure = new OperationId(2);
        var cancelled = new OperationId(3);
        JobId notStarted = new(11), mayRun = new(12), resolved = new(13);
        record.Apply(new OpProposed(refused, "job", digest, digest));
        record.Apply(new JobIntent(notStarted, refused, digest));
        record.Apply(new OpFailed(refused, digest, EffectCertainty.None, ErrorCodes.ToolHostFailed.Value));
        record.Apply(new OpProposed(unsure, "job", digest, digest));
        record.Apply(new JobIntent(mayRun, unsure, digest));
        record.Apply(new OpFailed(unsure, digest, EffectCertainty.Unknown, ErrorCodes.ToolHostFailed.Value));
        record.Apply(new OpProposed(cancelled, "job", digest, digest));
        record.Apply(new JobIntent(resolved, cancelled, digest));
        record.Apply(new OpCancelled(cancelled, EffectCertainty.Unknown));
        Assert.Equal((false, true, true, 2), (record.Jobs.IsLive(notStarted), record.Jobs.IsLive(mayRun), record.Jobs.IsLive(resolved), record.Jobs.Live));

        // An unknown effect resolved to none later ends the job it was to start.
        record.Apply(new OpEffectResolved(cancelled, EffectCertainty.None));
        Assert.Equal((false, 1), (record.Jobs.IsLive(resolved), record.Jobs.Live));
    }

    internal static string JobOf(IReadOnlyList<ModelRequest> requests) =>
        JobOf(requests[^1].Messages.OfType<ToolResultMessage>().Last().Content);

    /// <summary>The first job id in <paramref name="text"/>.</summary>
    internal static string JobOf(string text) => JobPattern().Match(text).Value;

    internal static async Task<ToolHostResult> AnswerAsync(ScriptedCall call, int count)
    {
        string job = JobPattern().Match(System.Text.Encoding.UTF8.GetString(call.Call.ArgsCanonical.Span)).Value;
        if (count == 1)
        {
            return ScriptedToolHost.Succeeded(call, "{\"action\":\"start\",\"jobId\":\"" + job + "\",\"state\":\"running\",\"pid\":4242,\"outputBytes\":0,\"tail\":\"\"}", EffectCertainty.Committed);
        }

        if (count == 2)
        {
            return ScriptedToolHost.Succeeded(call, "{\"action\":\"status\",\"jobId\":\"" + job + "\",\"state\":\"running\",\"pid\":4242,\"outputBytes\":5,\"tail\":\"build\"}");
        }

        byte[] output = "error: it broke\n"u8.ToArray();
        await call.Output.WriteAsync(new ToolOutputChunk("output", output, Seq: 0), call.Cancellation);
        return ScriptedToolHost.Succeeded(
            call,
            "{\"action\":\"status\",\"jobId\":\"" + job + "\",\"state\":\"exited\",\"pid\":4242,\"exitCode\":2,\"outputBytes\":16,\"tail\":\"error: it broke\\n\"}",
            streams: [new StreamSummary("output", output.Length, Sha256Digest.Compute(output))]);
    }

    [GeneratedRegex("job_[0-9a-f]{32}", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex JobPattern();
}
