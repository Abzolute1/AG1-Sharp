using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The stall triple and the <c>NoProgress</c> stall (design spec P4.4 contract 12; plan revision 44,
/// design notes G7, R9, R10): every turn of a goal that ended normally and ran a tool call ends with
/// its triple, and only such turns count (audit 2026-12-02 G10); the third counted turn end in a row with the same triple
/// stalls an executing goal in the batch of that <c>turn.ended</c>; progress starts the count again; a planned goal does not
/// stall.
/// </summary>
public sealed class StallTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Spec(GoalMode mode = GoalMode.Direct) => new("Ship it", [], mode);

    /// <summary>A look that changes nothing, each one of its own so the repetition guard never sees two alike: it makes its turn one that counts.</summary>
    private static IReadOnlyList<Contracts.Model.ModelEvent> Look(int number) => Call("ls", "{\"path\":\"look" + number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"}");

    [Fact]
    public async Task Each_turn_of_a_goal_ends_with_its_triple_as_contract_12_states_its_three_parts()
    {
        var model = new ReactiveModel(_ => Look(1), _ => ModelScript.Say("Started."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Spec(), Ct);

        TurnEnded ended = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TurnEnded>());
        Sha256Digest stat = (await bench.Tools.GetWorkspaceRevisionAsync(session.SessionId, default, WorkspaceRevisionMode.Stat, Ct)).Revision;
        Assert.Equal(stat, ended.SourceRevision);
        Assert.Equal(Sha256Digest.Compute("""[{"status":"None","verifier":"dotnet.build"},{"status":"None","verifier":"dotnet.test"}]"""u8), ended.VerificationStatus);
        Assert.Equal(Sha256Digest.Compute("""{"checks":[],"entries":[],"todos":[]}"""u8), ended.Progress);
    }

    [Fact]
    public async Task The_third_turn_end_in_a_row_with_the_same_triple_stalls_an_executing_goal_in_its_batch()
    {
        var model = new ReactiveModel(_ => Look(1), _ => ModelScript.Say("One."), _ => Look(2), _ => ModelScript.Say("Two."), _ => Look(3), _ => ModelScript.Say("Three."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Spec(), Ct);
        await session.PromptAsync("go on", Ct);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<GoalStalled>());
        await session.PromptAsync("go on", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        int third = events.Select((payload, index) => (payload, index)).Where(static pair => pair.payload is TurnEnded).Select(static pair => pair.index).Last();
        Assert.Equal(new GoalStalled(Assert.Single(events.OfType<GoalStarted>()).GoalId, StallReason.NoProgress), events[third + 1]);
        // All three turns ended with one and the same triple.
        Assert.Equal(3, events.OfType<TurnEnded>().Count());
        Assert.Single(events.OfType<TurnEnded>().Select(static ended => (ended.SourceRevision, ended.VerificationStatus, ended.Progress)).Distinct());
    }

    [Fact]
    public async Task Progress_starts_the_count_again_and_a_planned_goal_never_stalls()
    {
        var model = new ReactiveModel(
            _ => Look(1),
            _ => ModelScript.Say("One."),
            _ => Call("todo", """{"op":"add","text":"write the test"}"""),
            _ => ModelScript.Say("Two."),
            _ => Look(2),
            _ => ModelScript.Say("Three."),
            _ => Look(3),
            _ => ModelScript.Say("Planning one."),
            _ => Look(4),
            _ => ModelScript.Say("Planning two."),
            _ => Look(5),
            _ => ModelScript.Say("Planning three."),
            _ => Look(6),
            _ => ModelScript.Say("Planning four."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Spec(), Ct);
        await session.PromptAsync("add a todo", Ct);
        await session.PromptAsync("go on", Ct);

        // The todo changed the triple at turn 2, so turns 2 and 3 count 1 and 2: no stall yet.
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<GoalStalled>());
        await session.CancelGoalAsync("try planning", Ct);

        await session.StartGoalAsync(Spec(GoalMode.PlanFirst), Ct);
        for (int i = 0; i < 3; i++)
        {
            await session.PromptAsync("think", Ct);
        }

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<GoalStalled>());
        Assert.All(events.OfType<TurnEnded>(), static ended => Assert.NotNull(ended.Progress));
    }

    [Fact]
    public async Task A_revision_that_cannot_be_read_counts_as_no_progress_rather_than_a_turn_that_cannot_end()
    {
        var model = new ReactiveModel(_ => Look(1), _ => ModelScript.Say("Started."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.RevisionFault = mode => mode == WorkspaceRevisionMode.Stat ? new ToolException(ErrorCodes.SourceTooLargeToCertify, "Too many files.") : null;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Spec(), Ct);

        TurnEnded ended = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TurnEnded>());
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes("unavailable:" + ErrorCodes.SourceTooLargeToCertify.Value)), ended.SourceRevision);
        Assert.Equal(TurnOutcome.EndTurn, ended.Outcome);
    }

    [Fact]
    public async Task Twenty_reads_and_searches_do_not_start_the_count_again()
    {
        // AC-4.15: inspection alone never resets the stall signal.
        var steps = new List<Func<IReadOnlyList<Contracts.Model.ModelRequest>, IReadOnlyList<Contracts.Model.ModelEvent>>> { _ => Look(1), _ => ModelScript.Say("Started.") };
        for (int file = 0; file < 10; file++)
        {
            string read = "{\"path\":\"notes/" + file.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".md\"}";
            string grep = "{\"pattern\":\"entry " + file.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"}";
            steps.Add(_ => Call("read", read));
            steps.Add(_ => Call("grep", grep));
        }

        steps.Add(_ => ModelScript.Say("Looked."));
        steps.Add(_ => Look(2));
        steps.Add(_ => ModelScript.Say("Still looking."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        for (int file = 0; file < 10; file++)
        {
            bench.Tools.Files["notes/" + file.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".md"] = "entry " + file.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Spec(), Ct);
        await session.PromptAsync("look around", Ct);
        await session.PromptAsync("go on", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(20, events.OfType<OpSucceeded>().Count(succeeded => events.OfType<OpProposed>().Any(proposed => proposed.OperationId == succeeded.OperationId && proposed.Kind is "read" or "grep")));
        Assert.Equal(StallReason.NoProgress, Assert.Single(events.OfType<GoalStalled>()).Reason);
    }

    [Fact]
    public async Task An_edit_starts_the_count_again()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Say("Started."),
            _ => Call("write", "{\"path\":\"notes.md\",\"content\":\"changed\",\"expectedSha256\":\"" + Testing.Tools.ScriptedToolHost.Hex(Testing.Tools.ScriptedToolHost.DigestOf("first")) + "\"}"),
            _ => ModelScript.Say("Edited."),
            _ => ModelScript.Say("Two."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files["notes.md"] = "first";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Spec(), Ct);
        await session.PromptAsync("edit", Ct);
        await session.PromptAsync("go on", Ct);

        // The edit changed the source revision at turn 2, so turns 2 and 3 count 1 and 2.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(2, events.OfType<TurnEnded>().Select(static ended => ended.SourceRevision).Distinct().Count());
        Assert.Empty(events.OfType<GoalStalled>());
    }

    [Fact]
    public async Task A_check_adds_what_it_found_to_the_progress_part_as_revision_58_states_it()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Say("Started."),
            _ => Call("check", """{"kind":"test","verifier":"dotnet"}"""),
            _ => ModelScript.Say("Checked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Spec(), Ct);
        await session.PromptAsync("check", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        // Before any write a check is the goal's baseline; the flag is left out of what it found, as are its id, output and exit code.
        VerificationRecorded receipt = Assert.Single(events.OfType<VerificationRecorded>());
        Assert.True(receipt.Baseline);
        // Plan revision 58, S1: keys in order.
        string check = "{\"argv\":\"" + receipt.ArgvDigest + "\",\"config\":\"" + receipt.VerifierConfigDigest + "\",\"sourceAfter\":\"" + receipt.SourceRevisionAfter
            + "\",\"sourceBefore\":\"" + receipt.SourceRevisionBefore + "\",\"status\":\"" + receipt.Status + "\",\"verifier\":\"" + receipt.VerifierId + "\"}";
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes("{\"checks\":[" + check + "],\"entries\":[],\"todos\":[]}")), events.OfType<TurnEnded>().Last().Progress);
    }

    [Fact]
    public async Task A_verifier_status_change_starts_the_count_again_and_unchanged_rechecks_stall_at_the_third_turn_end()
    {
        // AC-4.15 and finding A3 (plan revision 58): a re-run of an unchanged check alters none of the three parts.
        var model = new ReactiveModel(
            _ => Look(1),
            _ => ModelScript.Say("Started."),
            _ => Call("check", """{"kind":"test","verifier":"dotnet"}"""),
            _ => ModelScript.Say("Checked."),
            _ => Call("check", """{"kind":"test","verifier":"dotnet"}"""),
            _ => ModelScript.Say("Checked again."),
            _ => Call("check", """{"kind":"test","verifier":"dotnet"}"""),
            _ => ModelScript.Say("And again."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Spec(), Ct);
        await session.PromptAsync("check", Ct);
        await session.PromptAsync("check again", Ct);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<GoalStalled>());
        await session.PromptAsync("and again", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TurnEnded[] ends = [.. events.OfType<TurnEnded>()];
        Assert.Equal(4, ends.Length);
        Assert.NotEqual(ends[0].VerificationStatus, ends[1].VerificationStatus);
        Assert.NotEqual(ends[0].Progress, ends[1].Progress);
        Assert.Single(ends[1..].Select(static ended => (ended.SourceRevision, ended.VerificationStatus, ended.Progress)).Distinct());
        int last = events.Select((payload, index) => (payload, index)).Where(static pair => pair.payload is TurnEnded).Select(static pair => pair.index).Last();
        Assert.Equal(new GoalStalled(Assert.Single(events.OfType<GoalStarted>()).GoalId, StallReason.NoProgress), events[last + 1]);
        Assert.Equal(StallReason.NoProgress, Assert.Single(events.OfType<GoalStalled>()).Reason);
        // The second re-run is the third identical call: the guard refused it once, which does not stall.
        Assert.Single(events.OfType<GuardBlocked>());
    }

    [Fact]
    public async Task Twenty_reads_searches_and_unchanged_checks_between_turn_ends_do_not_start_the_count_again()
    {
        // AC-4.15: eighteen reads and searches and two re-runs of an unchanged check, between two turn ends.
        var steps = new List<Func<IReadOnlyList<Contracts.Model.ModelRequest>, IReadOnlyList<Contracts.Model.ModelEvent>>>
        {
            _ => Look(1),
            _ => ModelScript.Say("Started."),
            _ => Call("check", """{"kind":"test","verifier":"dotnet"}"""),
            _ => ModelScript.Say("Checked."),
            _ => Call("check", """{"kind":"test","verifier":"dotnet"}"""),
        };
        for (int file = 0; file < 9; file++)
        {
            string read = "{\"path\":\"notes/" + file.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".md\"}";
            string grep = "{\"pattern\":\"entry " + file.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"}";
            steps.Add(_ => Call("read", read));
            steps.Add(_ => Call("grep", grep));
        }

        steps.Add(_ => Call("check", """{"kind":"test","verifier":"dotnet"}"""));
        steps.Add(_ => ModelScript.Say("Looked."));
        steps.Add(_ => Look(2));
        steps.Add(_ => ModelScript.Say("Still looking."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        for (int file = 0; file < 9; file++)
        {
            bench.Tools.Files["notes/" + file.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".md"] = "entry " + file.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Spec(), Ct);
        await session.PromptAsync("check", Ct);
        await session.PromptAsync("look around and check again", Ct);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<GoalStalled>());
        await session.PromptAsync("go on", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TurnEnded[] ends = [.. events.OfType<TurnEnded>()];
        Assert.Equal(4, ends.Length);
        Assert.Equal(18, events.OfType<OpSucceeded>().Count(succeeded => events.OfType<OpProposed>().Any(proposed => proposed.OperationId == succeeded.OperationId && proposed.Kind is "read" or "grep")));
        // Two checks ran and recorded receipts; the third identical one was refused by the guard, once.
        Assert.Equal(2, events.OfType<VerificationRecorded>().Count());
        Assert.Single(events.OfType<GuardBlocked>());
        Assert.Single(ends[1..].Select(static ended => (ended.SourceRevision, ended.VerificationStatus, ended.Progress)).Distinct());
        Assert.Equal(StallReason.NoProgress, Assert.Single(events.OfType<GoalStalled>()).Reason);
    }
}
