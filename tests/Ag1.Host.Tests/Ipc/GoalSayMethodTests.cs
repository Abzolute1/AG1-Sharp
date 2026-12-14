using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>goal.say</c> through the Host (2026-12-11): the owner's message to a goal the Host carries on is answered once the turn that carries it
/// has started, and that turn reads as the owner's in the conversation, its prompt the owner's words; the method is the owner's, and a goal
/// nothing carries on refuses it, naming the command that gives it.
/// </summary>
public sealed class GoalSayMethodTests
{
    private const string Words = "Use the blue folder for the notes.";

    /// <summary>A turn that waits in its shell until the test creates <c>go.txt</c>, after it has created <paramref name="name"/>.</summary>
    private static IReadOnlyList<Contracts.Model.ModelEvent> Waiting(string id, string name) =>
        ModelScript.Call((id, "shell", "{\"command\":\"Set-Content -LiteralPath " + name + " -Value x; while (-not (Test-Path go.txt)) { Start-Sleep -Milliseconds 100 }\"}"));

    [Fact]
    public async Task The_owners_message_to_a_goal_at_work_starts_its_next_turn_as_the_owners_and_is_answered_with_that_turn()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        string script = HostBench.Script(
            Waiting("w1", "first.txt"), ModelScript.Say("First step done."),
            Waiting("w2", "second.txt"), ModelScript.Say("Second step done."),
            Waiting("w3", "third.txt"), ModelScript.Say("Third step done."),
            ModelScript.Say("One."), ModelScript.Say("Two."), ModelScript.Say("Three."));
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(TestContext.Current.CancellationToken))[0].WorkspaceId, script);

        // Before the goal: nothing to give a message to.
        HostCallException none = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalSayBody, GoalSayResultBody>(UiMethods.GoalSay, new GoalSayBody(session.SessionId, Words)));

        Task<TurnResultBody> goal = owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", Mode: GoalModes.Direct, Budgets: new GoalBudgetBody()));
        await HostBench.FileCreatedAsync(root, "first.txt");
        HostCallException byAutomation = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<GoalSayBody, GoalSayResultBody>(UiMethods.GoalSay, new GoalSayBody(session.SessionId, Words)));
        Task<GoalSayResultBody> said = owner.CallAsync<GoalSayBody, GoalSayResultBody>(UiMethods.GoalSay, new GoalSayBody(session.SessionId, Words));

        // The goal's first turn runs until go.txt is there, and the message was sent before that: the answer can only name a later turn.
        await File.WriteAllTextAsync(Path.Combine(root, "go.txt"), "go", TestContext.Current.CancellationToken);
        GoalSayResultBody given = await said.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        await goal;

        Assert.Equal(ErrorCodes.GoalPhaseInvalid.Value, none.Code);
        Assert.Contains("has no goal, so the message was not given", none.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, byAutomation.Code);
        Assert.Contains("A message to a goal is the owner's", byAutomation.Message, StringComparison.Ordinal);

        // The turn that carries it is the owner's: its prompt is the message, and it has no goal turn number. It is the turn after the one
        // that ran when the Host took the message (GoalSayTests pins that on the actor, where the taking is seen). Over the pipe nothing
        // shows the taking, and the test holds no clock: that is the second turn, or the third when the first ended before the Host had
        // taken it. The goal's turns go on after it, numbered on.
        IReadOnlyList<TurnStarted> started = [.. (await bench.EventsAsync()).OfType<TurnStarted>()];
        int at = started.Select(static turn => turn.TurnId).ToList().IndexOf(given.TurnId);
        Assert.InRange(at, 1, 2);
        Assert.Equal(Enumerable.Range(0, 6).Select(index => index == 0 || index == at ? (int?)null : index + 1), started.Select(static turn => turn.GoalTurn));
        ConversationBody read = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 10));
        ConversationTurnBody carried = read.Turns.Single(turn => turn.TurnId == given.TurnId);
        Assert.Equal((Words, (int?)null), (carried.Prompt, carried.GoalTurn));
    }

    [Fact]
    public async Task A_resume_with_a_message_makes_it_the_first_turn_and_answers_with_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        string script = HostBench.Script(
            ModelScript.Say("Stopping."), ModelScript.Say("One."), ModelScript.Say("Two."),
            ModelScript.Say("In the blue folder now."), ModelScript.Say("Four."), ModelScript.Say("Five."), ModelScript.Say("Six."));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, script);

        // Three bare answers leave the goal at work with nothing carrying it on; it is paused, and a message is refused with the resume.
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", Budgets: new GoalBudgetBody()));
        HostCallException idle = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalSayBody, GoalSayResultBody>(UiMethods.GoalSay, new GoalSayBody(session.SessionId, Words)));
        await owner.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalPause, new GoalResumeBody(session.SessionId));
        HostCallException paused = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalSayBody, GoalSayResultBody>(UiMethods.GoalSay, new GoalSayBody(session.SessionId, Words)));
        HostCallException pauseWithWords = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalPause, new GoalResumeBody(session.SessionId, Say: Words)));

        GoalResumeResultBody resumed = await owner.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalResume, new GoalResumeBody(session.SessionId, Say: Words));

        Assert.Contains($"'ag1s goal continue {session.SessionId} --say \"{Words}\"'", idle.Message, StringComparison.Ordinal);
        Assert.Contains($"'ag1s goal resume {session.SessionId} --say \"{Words}\"'", paused.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.TextMalformed.Value, pauseWithWords.Code);
        TurnStarted first = (await bench.EventsAsync()).OfType<TurnStarted>().ElementAt(3);
        Assert.Equal((first.TurnId, (int?)null), (resumed.TurnId!.Value, first.GoalTurn));
        ConversationBody read = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 10));
        Assert.Equal(Words, read.Turns.Single(turn => turn.TurnId == first.TurnId).Prompt);
    }
}
