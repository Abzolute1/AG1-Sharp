using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Undo;

/// <summary>
/// The owner's undo of a write or an edit (design spec P4.4 contract 18, AC-4.20; plan revision 50, U1 to U7):
/// what cannot be undone is refused before anybody is asked and leaves no outcome; the file is compared with what the
/// change left; the owner is asked about exactly that; the restore is an operation of its own, started in the journal
/// before the file is touched and decided by the policy as every write is; the outcome and the approval are one
/// batch; a change is undone at most once.
/// </summary>
public sealed class UndoTests
{
    private const string Create = """{"path":"notes.txt","content":"new\n","expectedSha256":"absent"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task What_cannot_be_undone_is_refused_before_anybody_is_asked_and_leaves_no_outcome()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            ModelScript.Call(("c2", "write", Replace("old\n", "new\n"))),
            ModelScript.Say("Done."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = "old\n";
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("change the notes", Ct);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId read = Proposed(events, "read");
        OperationId write = Proposed(events, "write");
        var owner = new Owner(bench, session.SessionId);

        string notChange = await RefusedAsync(session, read, owner);
        Assert.True(Kernel.Undo.UndoRun.MaxImageBytes > 700 * 1024);
        string unknown = await RefusedAsync(session, OperationId.New(bench.Journal.Ids), owner);
        bench.Tools.Files["notes.txt"] = "changed by someone else\n";
        string changed = await RefusedAsync(session, write, owner);
        bench.Tools.Files.Remove("notes.txt");
        string missing = await RefusedAsync(session, write, owner);

        Assert.Contains("is a read operation", notChange, StringComparison.Ordinal);
        Assert.Contains("has no operation", unknown, StringComparison.Ordinal);
        Assert.Contains("has changed since", changed, StringComparison.Ordinal);
        Assert.Contains("no longer exists", missing, StringComparison.Ordinal);
        Assert.Empty(owner.Asked);
        events = await bench.EventsAsync(session.SessionId);
        Assert.DoesNotContain(events, static payload => payload is UndoCompleted or UndoNotApplied or ApprovalControlConsumed);
        Assert.DoesNotContain(events, static payload => payload is OpProposed { Kind: "undo.restore" });
    }

    [Fact]
    public async Task An_approved_undo_restores_the_file_once_through_an_operation_started_before_the_file_is_touched()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Replace("old\n", "new\n"))), ModelScript.Say("Done."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = "old\n";
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("change the notes", Ct);
        OperationId write = Proposed(await bench.EventsAsync(session.SessionId), "write");
        bool startedFirst = false;
        bench.Tools.BeforeExecute = async call =>
        {
            if (string.Equals(call.Tool, "restore", StringComparison.Ordinal))
            {
                IReadOnlyList<EventPayload> now = await bench.EventsAsync(session.SessionId);
                startedFirst = now.OfType<OpStarted>().Any(started => started.OperationId == call.OperationId) && string.Equals(bench.Tools.Files["notes.txt"], "new\n", StringComparison.Ordinal);
            }
        };
        var owner = new Owner(bench, session.SessionId);

        EventPayload outcome = await session.UndoAsync(write, owner.AskAsync, Ct);
        string again = await RefusedAsync(session, write, owner);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Sha256Digest after = ScriptedToolHost.DigestOf("new\n");
        Assert.Equal(new UndoCompleted(write, ScriptedToolHost.DigestOf("old\n"), after), outcome);
        Assert.Equal("old\n", bench.Tools.Files["notes.txt"]);
        Assert.True(startedFirst);
        OwnerQuestion asked = Assert.Single(owner.Asked);
        Assert.Equal((ApprovalSubjects.Undo, OwnerDecisionDigest.Undo(write, after)), (asked.Subject, asked.ActionDigest));
        Assert.Equal("notes.txt", asked.Fields[2].Value);
        Assert.Contains("4 bytes", asked.Fields[4].Value, StringComparison.Ordinal);
        int index = events.ToList().FindIndex(static payload => payload is UndoCompleted);
        Assert.Equal(new ApprovalControlConsumed(owner.Granted!.ApprovalId, owner.Granted.ActionDigest), events[index - 1]);
        OpStarted restore = events.OfType<OpStarted>().Last();
        Assert.Equal((after, ScriptedToolHost.DigestOf("old\n")), (restore.TargetBefore, restore.TargetIntended));
        Assert.Contains("undone once already (Completed)", again, StringComparison.Ordinal);
        Assert.Single(owner.Asked);
    }

    /// <summary>
    /// An edit made on a state only the disk knew (2026-12-11: the file changed since the session read it, by the model's own shell, a
    /// formatter or the owner's editor). Undo puts back exactly that state, byte order mark and CRLF included, from the journal alone,
    /// after a restart of the Host: the edit's receipt names the state it was made on and carries its bytes.
    /// </summary>
    [Fact]
    public async Task Undoing_an_edit_of_a_file_changed_since_it_was_read_restores_that_unrecorded_state_after_a_restart()
    {
        const string Seen = "﻿one\r\ntwo\r\n";
        const string Unrecorded = "﻿one\r\ntwo\r\nadded by the shell\r\n";
        KernelBench? held = null;
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            _ =>
            {
                held!.Tools.Files["notes.txt"] = Unrecorded;
                return ModelScript.Call(("c2", "edit", """{"path":"notes.txt","edits":[{"oldText":"two","newText":"2"}]}"""));
            },
            _ => ModelScript.Say("Done."));
        KernelBench bench = await KernelBench.CreateAsync();
        await using (bench)
        {
            held = bench;
            bench.ModelOverride = model;
            bench.Tools.Edits();
            await bench.SetModeAsync(SessionMode.Autonomous);
            bench.Tools.Files["notes.txt"] = Seen;
            SessionActor session = await bench.StartSessionAsync();
            await session.PromptAsync("change the notes", Ct);
            Assert.Equal("﻿one\r\n2\r\nadded by the shell\r\n", bench.Tools.Files["notes.txt"]);
            OperationId edit = Proposed(await bench.EventsAsync(session.SessionId), "edit");

            await bench.CrashAndRestartAsync();
            SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
            var owner = new Owner(bench, session.SessionId);
            EventPayload outcome = await reopened.UndoAsync(edit, owner.AskAsync, Ct);

            Assert.Equal(new UndoCompleted(edit, ScriptedToolHost.DigestOf(Unrecorded), ScriptedToolHost.DigestOf("﻿one\r\n2\r\nadded by the shell\r\n")), outcome);
            Assert.Equal(Unrecorded, bench.Tools.Files["notes.txt"]);
        }
    }

    [Fact]
    public async Task A_before_image_larger_than_one_restore_carries_is_refused_before_anybody_is_asked()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Replace(new string('a', 800 * 1024), "small\n"))), ModelScript.Say("Done."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = new string('a', 800 * 1024);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("shrink the notes", Ct);
        OperationId write = Proposed(await bench.EventsAsync(session.SessionId), "write");
        var owner = new Owner(bench, session.SessionId);

        string refused = await RefusedAsync(session, write, owner);

        Assert.Contains("819200 bytes, more than one restore carries", refused, StringComparison.Ordinal);
        Assert.Empty(owner.Asked);
        Assert.Equal("small\n", bench.Tools.Files["notes.txt"]);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("nonempty", false)]
    public async Task Without_a_before_stream_only_the_digest_of_zero_bytes_can_be_restored(string old, bool restorable)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Replace(old, "new\n"))), ModelScript.Say("Done."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = old;
        bench.Tools.On("write", async call =>
        {
            if (call.IsPreview)
            {
                return await bench.Tools.WriteAsync(call);
            }

            bench.Tools.Files["notes.txt"] = "new\n";
            var target = new Contracts.Tools.TargetChange("notes.txt", ScriptedToolHost.DigestOf(old), ScriptedToolHost.DigestOf("new\n"));
            return ScriptedToolHost.Succeeded(call, "{\"preview\":false}", Domain.StateMachines.EffectCertainty.Committed, target, []);
        });
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("change the notes", Ct);
        OperationId write = Proposed(await bench.EventsAsync(session.SessionId), "write");
        var owner = new Owner(bench, session.SessionId);

        if (restorable)
        {
            EventPayload outcome = await session.UndoAsync(write, owner.AskAsync, Ct);
            Assert.Equal(new UndoCompleted(write, ScriptedToolHost.DigestOf(old), ScriptedToolHost.DigestOf("new\n")), outcome);
            Assert.Equal(string.Empty, bench.Tools.Files["notes.txt"]);
            Assert.Contains("0 bytes", Assert.Single(owner.Asked).Fields[4].Value, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("was not kept", await RefusedAsync(session, write, owner), StringComparison.Ordinal);
            Assert.Empty(owner.Asked);
            Assert.Equal("new\n", bench.Tools.Files["notes.txt"]);
        }
    }

    [Fact]
    public async Task A_receipt_whose_before_stream_is_not_the_image_it_names_is_not_restored_from()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Replace("old\n", "new\n"))), ModelScript.Say("Done."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = "old\n";
        bench.Tools.On("write", async call =>
        {
            if (call.IsPreview)
            {
                return await bench.Tools.WriteAsync(call);
            }

            // A receipt that names one image before the change and carries another.
            byte[] carried = "tampered\n"u8.ToArray();
            await call.Output.WriteAsync(new Domain.Tools.ToolOutputChunk("before", carried, Seq: 0), call.Cancellation);
            bench.Tools.Files["notes.txt"] = "new\n";
            var target = new Contracts.Tools.TargetChange("notes.txt", ScriptedToolHost.DigestOf("old\n"), ScriptedToolHost.DigestOf("new\n"));
            return ScriptedToolHost.Succeeded(call, "{\"preview\":false}", Domain.StateMachines.EffectCertainty.Committed, target, [new Contracts.Tools.StreamSummary("before", carried.Length, Sha256Digest.Compute(carried))]);
        });
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("change the notes", Ct);
        OperationId write = Proposed(await bench.EventsAsync(session.SessionId), "write");
        var owner = new Owner(bench, session.SessionId);

        string refused = await RefusedAsync(session, write, owner);

        Assert.Contains("was not kept", refused, StringComparison.Ordinal);
        Assert.Empty(owner.Asked);
        Assert.Equal("new\n", bench.Tools.Files["notes.txt"]);
    }

    [Fact]
    public async Task Nothing_is_undone_while_the_goal_is_being_planned()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Create)), ModelScript.Say("Done."), ModelScript.Say("Planning."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("write the notes", Ct);
        OperationId write = Proposed(await bench.EventsAsync(session.SessionId), "write");
        await session.StartGoalAsync(new Kernel.Goals.GoalSpec("Tidy the notes", [], Contracts.Events.GoalMode.PlanFirst), Ct);
        var owner = new Owner(bench, session.SessionId);

        string refused = await RefusedAsync(session, write, owner);

        Assert.Contains("is being planned", refused, StringComparison.Ordinal);
        Assert.Empty(owner.Asked);
        Assert.True(bench.Tools.Files.ContainsKey("notes.txt"));
    }

    [Fact]
    public async Task Undoing_a_created_file_removes_it()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Create)), ModelScript.Say("Done."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("write the notes", Ct);
        OperationId write = Proposed(await bench.EventsAsync(session.SessionId), "write");
        var owner = new Owner(bench, session.SessionId);

        EventPayload outcome = await session.UndoAsync(write, owner.AskAsync, Ct);

        Assert.Equal(new UndoCompleted(write, Sha256Digest.Zero, ScriptedToolHost.DigestOf("new\n")), outcome);
        Assert.False(bench.Tools.Files.ContainsKey("notes.txt"));
        Assert.Equal("removed", Assert.Single(owner.Asked).Fields[4].Value);
        Assert.Contains("is removed, since the change created it", owner.Asked[0].Fields[0].Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_interactive_mode_the_restore_is_asked_as_a_write_and_a_denial_or_a_change_in_between_is_not_applied()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Replace("old\n", "new\n"))), ModelScript.Say("Done."));
        bench.Tools.Files["notes.txt"] = "old\n";
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("change the notes", Ct);
        OperationId write = Proposed(await bench.EventsAsync(session.SessionId), "write");
        var owner = new Owner(bench, session.SessionId);

        // The owner approves the undo, and denies the write that would restore the file.
        bench.Presenter.Deny();
        EventPayload denied = await session.UndoAsync(write, owner.AskAsync, Ct);

        Assert.Equal(write, Assert.IsType<UndoNotApplied>(denied).OperationId);
        Assert.Contains("the restore was denied", ((UndoNotApplied)denied).Reason, StringComparison.Ordinal);
        Assert.Equal("new\n", bench.Tools.Files["notes.txt"]);
        Assert.Equal("restore", bench.Presenter.Shown[^1].Tool);
        Assert.Contains("you are asked again for the write itself", owner.Asked[0].Fields[^1].Value, StringComparison.Ordinal);
        Assert.Contains("undone once already (NotApplied)", await RefusedAsync(session, write, owner), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_changed_between_the_check_and_the_restore_is_left_as_it_is()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Replace("old\n", "new\n"))), ModelScript.Say("Done."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = "old\n";
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("change the notes", Ct);
        OperationId write = Proposed(await bench.EventsAsync(session.SessionId), "write");
        var owner = new Owner(bench, session.SessionId, () => bench.Tools.Files["notes.txt"] = "someone else's\n");

        EventPayload outcome = await session.UndoAsync(write, owner.AskAsync, Ct);

        Assert.Contains("the restore failed (AG1-PTH-", Assert.IsType<UndoNotApplied>(outcome).Reason, StringComparison.Ordinal);
        Assert.Equal("someone else's\n", bench.Tools.Files["notes.txt"]);
    }

    [Fact]
    public async Task A_denial_by_the_owner_and_a_mode_that_denies_every_write_change_nothing()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Replace("old\n", "new\n"))), ModelScript.Say("Done."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = "old\n";
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("change the notes", Ct);
        OperationId write = Proposed(await bench.EventsAsync(session.SessionId), "write");
        var refusal = new Ag1Exception(ErrorCodes.ActionDenied, "The owner denied it.");
        Assert.Same(refusal, await Assert.ThrowsAsync<Ag1Exception>(() => session.UndoAsync(write, (_, _) => Task.FromException<ControlConsumption>(refusal), Ct)));
        await bench.SetModeAsync(SessionMode.ReadOnly);
        var owner = new Owner(bench, session.SessionId);
        string readOnly = await RefusedAsync(session, write, owner);

        Assert.Contains("denies the restore", readOnly, StringComparison.Ordinal);
        Assert.Empty(owner.Asked);
        Assert.Equal("new\n", bench.Tools.Files["notes.txt"]);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.DoesNotContain(events, static payload => payload is UndoCompleted or UndoNotApplied or OpProposed { Kind: "undo.restore" });
    }

    private static string Replace(string from, string to) =>
        "{\"path\":\"notes.txt\",\"content\":\"" + to.Replace("\n", "\\n", StringComparison.Ordinal) + "\",\"expectedSha256\":\"" + ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(from)) + "\"}";

    private static OperationId Proposed(IReadOnlyList<EventPayload> events, string kind) =>
        events.OfType<OpProposed>().Last(proposed => string.Equals(proposed.Kind, kind, StringComparison.Ordinal)).OperationId;

    private static async Task<string> RefusedAsync(SessionActor session, OperationId operation, Owner owner)
    {
        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => session.UndoAsync(operation, owner.AskAsync, Ct));
        Assert.Equal(ErrorCodes.UndoNotPossible, refused.Code);
        return refused.Message;
    }

    /// <summary>The owner who sent the undo: asked, and approving, as the Host's host-control question is answered.</summary>
    private sealed class Owner(KernelBench bench, SessionId session, Action? afterApproving = null)
    {
        public List<OwnerQuestion> Asked { get; } = [];

        public ControlConsumption? Granted { get; private set; }

        public async Task<ControlConsumption> AskAsync(OwnerQuestion question, CancellationToken _)
        {
            Asked.Add(question);
            var id = ApprovalId.New(bench.Journal.Ids);
            await bench.AppendToSessionAsync(session, new ApprovalControlRequested(id, question.Subject, question.ActionDigest, question.PolicyRevision), new ApprovalGranted(id));
            Granted = new ControlConsumption(id, question.ActionDigest);
            afterApproving?.Invoke();
            return Granted;
        }
    }
}
