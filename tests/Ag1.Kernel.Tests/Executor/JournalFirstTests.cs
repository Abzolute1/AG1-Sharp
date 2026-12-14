using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// Design spec AC-3.03, SI-12, §7.4: the start of an operation is durable before its request leaves; an
/// operation whose outcome never arrived is interrupted with its effect unknown and is never run again; an
/// interrupted file change is settled afterwards by reading the file; and the model is told which it was.
/// </summary>
public sealed class JournalFirstTests
{
    private const string Old = "old\n";
    private const string New = "new\n";
    private const string Shell = """{"command":"Get-ChildItem"}""";
    private const string Interrupted = "The action was interrupted before its outcome arrived. ";
    private const string Unknown = "It is not known whether it had an effect; check before relying on it.";

    private static readonly string Overwrite =
        $$"""{"path":"out.txt","content":"new\n","expectedSha256":"{{ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(Old))}}"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_commands_action_digest_binds_exactly_what_the_tool_host_is_asked_to_start()
    {
        // Plan revision 30 (B-P3-01, S-P3-13): the Kernel binds the command, the interpreter and the time limit in the
        // action digest it journals, and sends the same binding to the tool host.
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)), ModelScript.Say("I see."));
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        Domain.Tools.ToolHostCall call = Assert.Single(bench.Tools.Calls);
        Domain.Tools.InterpreterIdentity powershell = bench.Tools.Environment.Interpreters.Single();
        Domain.Tools.CommandBinding binding = Tools.Text.ShellInvocation.Binding(powershell, "Get-ChildItem", cwd: null, call.TimeoutMs);
        Domain.Primitives.Sha256Digest expected = binding.Digest;
        Assert.Equal(expected, call.CommandDigest);
        Domain.Authority.ApprovalView shown = Assert.Single(bench.Presenter.Shown);
        Assert.Equal(binding.CommandLine, shown.Fields.Single(static field => string.Equals(field.Label, "Command line", StringComparison.Ordinal)).Value);
        OpProposed proposed = (await bench.EventsAsync(session.SessionId)).OfType<OpProposed>().Single();
        var action = new Domain.Authority.ActionDescriptor(
            "shell", call.ArgsDigest, call.Tier, call.WorkspaceId, 0, Domain.Policy.PolicyDocument.Default.Revision, call.SessionId, call.OperationId)
        {
            CommandDigest = expected,
        };
        Assert.Equal(Domain.Authority.ActionDigests.ComputeActionDigest(action), proposed.ActionDigest);
        Assert.Equal((proposed.ActionDigest, proposed.ActionDigest), (call.ActionDigest, shown.ActionDigest));
    }

    [Fact]
    public async Task The_start_of_every_operation_is_in_the_journal_before_its_request_leaves()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"path":"out.txt"}"""), ("c2", "shell", Shell)),
            ModelScript.Call(("c3", "write", Overwrite)),
            ModelScript.Say("Done."));
        bench.Tools.Files["out.txt"] = Old;
        bench.Presenter.Approve().Approve();
        SessionActor session = await bench.StartSessionAsync();
        var seen = new List<(bool Started, bool TicketConsumed, bool Settled)>();
        bench.Tools.BeforeExecute = async call =>
        {
            if (string.Equals(call.Tool, "digest", StringComparison.Ordinal))
            {
                return;
            }

            IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
            seen.Add((
                events.OfType<OpStarted>().Any(started => started.OperationId == call.OperationId && started.TicketId == call.TicketId),
                events.OfType<TicketConsumed>().Any(consumed => consumed.TicketId == call.TicketId && consumed.ActionDigest == call.ActionDigest),
                events.OfType<OpSucceeded>().Any(succeeded => succeeded.OperationId == call.OperationId)));
        };

        TurnResult result = await session.PromptAsync("go", Ct);

        // The read, the command, the dry run of the write, and the write.
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal(4, seen.Count);
        Assert.All(seen, static one => Assert.Equal((true, true, false), one));
        Assert.Equal(New, bench.Tools.Files["out.txt"]);
    }

    [Fact]
    public async Task A_command_whose_tool_host_dies_is_interrupted_with_its_effect_unknown_and_the_model_is_told_so()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)), ModelScript.Say("I see."));
        bench.Tools.Crash("shell");
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId operation = events.OfType<OpStarted>().Single().OperationId;
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal(new OpInterrupted(operation, EffectCertainty.Unknown), events.OfType<OpInterrupted>().Single());
        Assert.Empty(events.OfType<OpEffectResolved>());
        Assert.Single(bench.Tools.Calls);
        Assert.Contains(RequestText.ErrorLine(ErrorCodes.ToolInterrupted, Interrupted + Unknown), bench.Model.Requests[1].ToolResults().Single().Content, StringComparison.Ordinal);
        Assert.Contains($"interrupted: shell ({operation}) - it is not known whether it took effect", bench.Model.Requests[1].Tail(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_write_whose_tool_host_dies_is_looked_up_at_once_and_found_not_applied()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "write", """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""")),
            ModelScript.Say("I see."));
        bench.Tools.Crash("write", static call => !call.IsPreview);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OpStarted started = events.OfType<OpStarted>().Single(static one => one.TargetIntended is not null);
        Assert.Equal((Sha256Zero(), ScriptedToolHost.DigestOf(New)), (started.TargetBefore, started.TargetIntended));
        Assert.Equal(new OpInterrupted(started.OperationId, EffectCertainty.Unknown), events.OfType<OpInterrupted>().Single());
        Assert.Equal(new OpEffectResolved(started.OperationId, EffectCertainty.None), events.OfType<OpEffectResolved>().Single());
        Assert.Equal(["write.preview", "write", "write.resolve"], events.OfType<OpProposed>().Select(static proposed => proposed.Kind), StringComparer.Ordinal);
        Assert.Single(bench.Tools.Calls, static call => !KernelBench.IsPreview(call));
        Assert.Contains(RequestText.ErrorLine(ErrorCodes.ToolInterrupted, Interrupted + "Nothing was changed."), bench.Model.Requests[1].ToolResults().Single().Content, StringComparison.Ordinal);
        Assert.DoesNotContain("interrupted:", bench.Model.Requests[1].Tail(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_a_crash_a_started_command_is_interrupted_never_run_again_and_stays_unknown_on_resume()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)));
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Tools.Hang("shell", running);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();
        SessionId id = session.SessionId;

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await CallStarted.WaitAsync(running, turn, Ct);
        IReadOnlyList<EventPayload> before = await bench.EventsAsync(id);
        await bench.CrashAndRestartAsync();
        await Assert.ThrowsAnyAsync<Ag1Exception>(() => turn);
        bench.Answer(ModelScript.Say("Understood."));
        SessionActor reopened = await bench.OpenSessionAsync(id);

        // Started before the crash; interrupted, with the turn ended and the session suspended, after it.
        OperationId operation = before.OfType<OpStarted>().Single().OperationId;
        IReadOnlyList<EventPayload> after = await bench.EventsAsync(id);
        Assert.Empty(before.OfType<OpInterrupted>());
        Assert.Equal(new OpInterrupted(operation, EffectCertainty.Unknown), after.OfType<OpInterrupted>().Single());
        Assert.Equal(TurnOutcome.Interrupted, after.OfType<TurnEnded>().Single().Outcome);
        Assert.Equal(SessionState.Suspended, (await reopened.DescribeAsync()).State);
        Assert.Equal(ErrorCodes.SessionNotActive, (await Assert.ThrowsAsync<Ag1Exception>(() => reopened.PromptAsync("again", Ct))).Code);

        await reopened.ResumeAsync(Ct);
        TurnResult next = await reopened.PromptAsync("what happened?", Ct);

        Assert.Equal((TurnOutcome.EndTurn, "Understood."), (next.Outcome, next.FinalText));
        Assert.Single(bench.Tools.Calls);
        Assert.Empty((await bench.EventsAsync(id)).OfType<OpEffectResolved>());
        Assert.Contains(RequestText.ErrorLine(ErrorCodes.ToolInterrupted, Interrupted + Unknown), bench.Model.Requests[0].ToolResults().Single().Content, StringComparison.Ordinal);
        Assert.Contains($"interrupted: shell ({operation})", bench.Model.Requests[0].Tail(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Old, EffectCertainty.None, "Nothing was changed.")]
    [InlineData(New, EffectCertainty.Committed, "The file was checked afterwards: the change was applied.")]
    [InlineData("other\n", null, "The file was checked afterwards: it is neither as it was nor as the change intended. Read it before going on.")]
    public async Task On_resume_an_interrupted_write_is_settled_by_what_the_file_holds(string found, EffectCertainty? resolved, string told)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Overwrite)));
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Tools.Files["out.txt"] = Old;
        bench.Tools.Hang("write", running, static call => !call.IsPreview);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();
        SessionId id = session.SessionId;
        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await CallStarted.WaitAsync(running, turn, Ct);
        await bench.CrashAndRestartAsync();
        await Assert.ThrowsAnyAsync<Ag1Exception>(() => turn);

        // The Host is back. The file is as the crash left it: untouched, written, or changed by something else.
        bench.Tools.On("write", bench.Tools.WriteAsync);
        bench.Tools.Files["out.txt"] = found;
        bench.Answer(ModelScript.Say("Understood."));
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("what happened?", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(id);
        OpStarted started = events.OfType<OpStarted>().Single(static one => one.TargetIntended is not null);
        Assert.Equal((ScriptedToolHost.DigestOf(Old), ScriptedToolHost.DigestOf(New)), (started.TargetBefore, started.TargetIntended));
        Assert.Equal(new OpInterrupted(started.OperationId, EffectCertainty.Unknown), events.OfType<OpInterrupted>().Single());
        Assert.Equal(
            resolved is { } effect ? [new OpEffectResolved(started.OperationId, effect, ScriptedToolHost.DigestOf(found))] : [],
            events.OfType<OpEffectResolved>());
        Assert.Equal("write.resolve", events.OfType<OpProposed>().Last().Kind);

        // Nothing was run again, and the model is told which of the three it was.
        Assert.Single(bench.Tools.Calls, static call => !KernelBench.IsPreview(call));
        Assert.Equal(found, bench.Tools.Files["out.txt"]);
        Assert.Contains(RequestText.ErrorLine(ErrorCodes.ToolInterrupted, Interrupted + told), bench.Model.Requests[0].ToolResults().Single().Content, StringComparison.Ordinal);
        Assert.Equal(resolved is null, bench.Model.Requests[0].Tail().Contains($"interrupted: write ({started.OperationId})", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_second_resume_does_not_settle_an_operation_twice()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Overwrite)));
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Tools.Files["out.txt"] = Old;
        bench.Tools.Hang("write", running, static call => !call.IsPreview);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();
        SessionId id = session.SessionId;
        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await CallStarted.WaitAsync(running, turn, Ct);
        await bench.CrashAndRestartAsync();
        await Assert.ThrowsAnyAsync<Ag1Exception>(() => turn);
        bench.Tools.On("write", bench.Tools.WriteAsync);

        await (await bench.OpenSessionAsync(id)).ResumeAsync(Ct);
        await bench.CrashAndRestartAsync();
        await (await bench.OpenSessionAsync(id)).ResumeAsync(Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(id);
        Assert.Single(events.OfType<OpEffectResolved>());

        // The second crash found the session idle, so it stayed active and the second resume had nothing to do (revision 145).
        Assert.Single(events.OfType<SessionResumed>());
        Assert.Single(events.OfType<SessionSuspended>());
        Assert.Single(events.OfType<OpProposed>(), static proposed => string.Equals(proposed.Kind, "write.resolve", StringComparison.Ordinal));
    }

    private static Ag1.Domain.Primitives.Sha256Digest? Sha256Zero() => Ag1.Domain.Primitives.Sha256Digest.Zero;
}
