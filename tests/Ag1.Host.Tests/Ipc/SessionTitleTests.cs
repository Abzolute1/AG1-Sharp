using Ag1.Contracts.Ipc;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>session.list</c>'s title and last activity (plan revision 89, design notes C34): a session's first
/// prompt's first line, or its goal's objective, cut at 80 characters; none before its first turn; and the time of its last
/// event.
/// </summary>
public sealed class SessionTitleTests
{
    [Fact]
    public async Task A_session_is_titled_by_its_first_prompt_or_its_goal_and_says_when_it_was_last_active()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody prompted = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Sorted."), ModelScript.Say("Done.")));
        SessionInfoBody pursued = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Looking.")));
        SessionInfoBody untouched = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);
        await owner.PromptAsync(prompted.SessionId, "\n  Sort the notes by date  \nand then summarise them.");
        await owner.PromptAsync(prompted.SessionId, "A second prompt that is not the title.");
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(pursued.SessionId, "Tidy the notes"));

        SessionListBody listed = await owner.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());
        SessionInfoBody Find(SessionInfoBody wanted) => Assert.Single(listed.Sessions, session => session.SessionId == wanted.SessionId);

        Assert.Equal("Sort the notes by date", Find(prompted).Title);
        Assert.Equal("Tidy the notes", Find(pursued).Title);
        Assert.Null(Find(untouched).Title);
        Assert.NotNull(Find(prompted).LastActivityUtc);
        Assert.True(Find(prompted).LastActivityUtc >= Find(untouched).LastActivityUtc);
    }

    [Fact]
    public async Task A_session_is_titled_by_its_first_message_while_that_first_turn_still_runs()
    {
        // The desktop lists a chat from its first message on (2026-12-03): the title is there as soon as the turn starts, not when it ends.
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.SetModeAsync("locked-down");
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "write", """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""")), ModelScript.Say("Done.")));
        SessionListBody before = await owner.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());
        var asked = new TaskCompletionSource<ApprovalRequestedBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.OnApproval = shown =>
        {
            asked.TrySetResult(shown);
            return null;
        };

        Task<TurnResultBody> turn = owner.PromptAsync(session.SessionId, "Write the notes file\nwith today's date in it.");
        ApprovalRequestedBody question = await asked.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        SessionListBody during = await owner.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());
        bool ended = turn.IsCompleted;
        await owner.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, new ApprovalAnswerBody(question.ApprovalId, question.ActionDigest, Ag1.Domain.Authority.ApprovalDecision.Deny));
        await turn;

        Assert.Null(Assert.Single(before.Sessions).Title);
        SessionInfoBody running = Assert.Single(during.Sessions);
        Assert.False(ended);
        Assert.Equal(("Write the notes file", true), (running.Title, running.Busy == true));
    }

    [Fact]
    public void A_title_is_the_first_line_that_holds_anything_cut_at_80_characters()
    {
        Assert.Equal("First", SessionFacts.TitleOf("\n \n  First  \nSecond"));
        Assert.Null(SessionFacts.TitleOf(" \n\t\n"));
        string cut = SessionFacts.TitleOf(new string('a', 120))!;
        Assert.Equal(SessionFacts.MaxTitle, cut.Length);
        Assert.EndsWith("…", cut, StringComparison.Ordinal);
        Assert.Equal(new string('b', 80), SessionFacts.TitleOf(new string('b', 80)));
    }
}
