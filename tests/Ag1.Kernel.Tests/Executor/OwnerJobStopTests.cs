using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Tools;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The owner's stop of a background job, as the session records it (plan revision 95, design notes C39): the
/// Host has ended the process through its tool host, and the session writes <c>job.exited</c> with the end of the output by a
/// <c>status</c> read of its own, before the running turn next asks the model, or at once when no turn runs. The model is shown nothing of it,
/// and a job whose exit is already recorded is passed over.
/// </summary>
public sealed class OwnerJobStopTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_stop_during_a_turn_is_recorded_before_the_model_is_asked_again_and_the_model_is_shown_nothing_of_it()
    {
        SessionActor? session = null;
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"npm run watch"}"""),
            requests =>
            {
                session!.RecordJobStop(JobId.Parse(JobCallTests.JobOf(requests)));
                return Call("ls", "{}");
            },
            _ => ModelScript.Say("Carried on."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        session = await bench.StartSessionAsync();
        bench.Tools.On("job", call => new ValueTask<ToolHostResult>(JobCallTests.AnswerAsync(call, Starts(call) ? 1 : 3)));

        TurnResult turn = await session.PromptAsync("watch it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        JobIntent intent = Assert.Single(events.OfType<JobIntent>());
        JobExited exited = Assert.Single(events.OfType<JobExited>());
        Assert.Equal((intent.JobId, 2), (exited.JobId, exited.ExitCode));
        Assert.True(IndexOf(events, exited) < IndexOf(events, events.OfType<TurnEnded>().Single()));
        ToolHostCall status = Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "job" && !Starts(call));
        Assert.Contains("\"status\"", System.Text.Encoding.UTF8.GetString(status.ArgsCanonical.Span), StringComparison.Ordinal);
        Assert.Equal(("Carried on.", 3), (turn.FinalText, model.Requests.Count));
        Assert.DoesNotContain(model.Requests.SelectMany(static request => request.Messages).OfType<ToolResultMessage>(), static result => result.ToolCallId.StartsWith(OwnerJobStops.CallPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_stop_while_no_turn_runs_is_recorded_at_once_and_a_job_already_ended_is_passed_over()
    {
        SessionActor? session = null;
        JobId job = default;
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"npm run watch"}"""),
            _ => ModelScript.Say("Started."),
            _ =>
            {
                // A stop of a job whose exit is recorded, in a later turn, where its record would be a call of its own.
                session!.RecordJobStop(job);
                return Call("ls", "{}");
            },
            _ => ModelScript.Say("Nothing runs."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        session = await bench.StartSessionAsync();
        bench.Tools.On("job", call => new ValueTask<ToolHostResult>(JobCallTests.AnswerAsync(call, Starts(call) ? 1 : 3)));
        await session.PromptAsync("watch it", Ct);
        job = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<JobIntent>()).JobId;

        session.RecordJobStop(job);
        _ = await session.DescribeAsync();
        session.RecordJobStop(job);
        _ = await session.DescribeAsync();
        await session.PromptAsync("is it still running?", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((job, 2), (Assert.Single(events.OfType<JobExited>()).JobId, events.OfType<JobExited>().Single().ExitCode));
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "job" && !Starts(call));
        Assert.Equal(4, model.Requests.Count);
    }

    private static bool Starts(ScriptedCall call) => Starts(call.Call);

    private static bool Starts(ToolHostCall call) => call.ArgsCanonical.Span.IndexOf("\"start\""u8) >= 0;

    private static int IndexOf(IReadOnlyList<EventPayload> events, EventPayload payload) => events.ToList().IndexOf(payload);
}
