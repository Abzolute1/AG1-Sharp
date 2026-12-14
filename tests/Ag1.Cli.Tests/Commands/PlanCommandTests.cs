using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Policy;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s plan show|accept|reject &lt;session&gt;</c> (2026-12-10): from a terminal that does not drive the turn, the owner reads the plan
/// put to them, every step in full with its digest, and answers it through <c>approval.answer</c>, only for the digest that was read; a
/// rejection's words reach the model.
/// </summary>
public sealed class PlanCommandTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_owner_reads_the_plan_from_another_terminal_after_its_window_left_and_answers_it_only_for_the_digest_read()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await bench.GrantAsync(bench.NewDirectory());
        TestClient starter = await bench.ConnectAsync();
        await using TestClient watcher = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await watcher.SubscribeAsync();
        SessionInfoBody session = await starter.CreateSessionAsync(
            (await bench.Grants.ListAsync(Ct))[0].WorkspaceId,
            HostBench.Script(
                ModelScript.Call(("c1", "submit_plan", """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"check":"node --test test/store.test.js","expect":"pass 3"}]}""")),
                ModelScript.Call(("c2", "submit_plan", """{"op":"submit","title":"Build the store"}""")),
                ModelScript.Say("I will revise it."),
                ModelScript.Call(("c3", "submit_plan", """{"op":"submit","title":"Build the store, split"}""")),
                ModelScript.Say("Working.")));
        Task<TurnResultBody> goal = starter.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Build the store", Mode: GoalModes.PlanFirst));
        await starter.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static asked => asked.Reasons.Contains(AskReason.PlanAcceptance), goal);
        string hex = Convert.ToHexStringLower(starter.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Last(static asked => asked.Reasons.Contains(AskReason.PlanAcceptance)).ActionDigest.ToArray());
        string id = session.SessionId.ToString();

        // The window that started the goal leaves; the plan waits for an owner past the grace period, and the turn runs on.
        await starter.DisposeAsync();
        (int shown, ScriptedTerminal read) = await AgAsync(bench, "plan", "show", id);
        (int wrong, ScriptedTerminal other) = await AgAsync(bench, "plan", "accept", id, hex.StartsWith("000000", StringComparison.Ordinal) ? "111111" : "000000");
        (int shortened, _) = await AgAsync(bench, "plan", "accept", id, "abc");

        // Another owner's window attends, without answering, so the plan drafted again is put to someone rather than refused headless.
        await using TestClient window = await bench.ConnectAsync();
        await window.CallAsync<SessionRefBody, EmptyBody>(SessionMethods.Attend, new SessionRefBody(session.SessionId));
        (int rejected, ScriptedTerminal answered) = await AgAsync(bench, "plan", "reject", id, hex[..12], "--reason", "Split the store step in two.");
        await watcher.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, static stored => string.Equals(stored.Type, EventTypes.PlanRejected, StringComparison.Ordinal));
        await window.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, asked => asked.Reasons.Contains(AskReason.PlanAcceptance) && !string.Equals(Convert.ToHexStringLower(asked.ActionDigest.ToArray()), hex, StringComparison.Ordinal));
        (int second, ScriptedTerminal again) = await AgAsync(bench, "plan", "show", id);
        string next = again.Output[(again.Output.IndexOf("digest ", StringComparison.Ordinal) + 7)..][..12];
        (int accepted, ScriptedTerminal took) = await AgAsync(bench, "plan", "accept", id, next);
        await watcher.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, static stored => string.Equals(stored.Type, EventTypes.PlanAccepted, StringComparison.Ordinal));

        Assert.Equal((ExitCodes.Success, ExitCodes.Failure, ExitCodes.Usage, ExitCodes.Success), (shown, wrong, shortened, rejected));
        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (second, accepted));
        Assert.Contains($"plan put to you, digest {hex}", read.Output, StringComparison.Ordinal);
        Assert.Contains("  Step S1: Write the store", read.Output, StringComparison.Ordinal);
        Assert.Contains($"answer: ag1s plan accept {id} {hex[..12]}", read.Output, StringComparison.Ordinal);
        Assert.Contains(other.Errors, static error => error.Contains("it is not the plan you read", StringComparison.Ordinal));
        Assert.Contains($"rejected the plan of {id}, with your words: its goal drafts it again", answered.Output, StringComparison.Ordinal);
        Assert.Contains($"accepted the plan of {id}: its goal works it step by step", took.Output, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal("the user said: Split the store step in two.", Assert.Single(events.OfType<PlanRejected>()).Reason);
        Assert.Null(Assert.Single(events.OfType<PlanAccepted>()).ByRule);
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        var terminal = new ScriptedTerminal { IsInteractive = true };
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
