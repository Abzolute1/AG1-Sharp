using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// A page nobody can see stops once no turn of its chat runs (handoff 10.48: the invisible desktop of a headless run drew a three.js game
/// 75 minutes after its goal ended). On the desk's clock: kept while a turn runs, let go an idle time after the last action once none
/// does, loaded again by the chat's next read; a pane the owner can see is never let go.
/// </summary>
public sealed class PreviewIdleTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private const string Origin = "http://127.0.0.1:50123";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_page_nobody_sees_is_kept_while_a_turn_runs_let_go_once_none_does_and_loaded_again_by_the_next_read()
    {
        FakeTimeProvider time = TestClock.Create();
        var desk = new PreviewDesk(new InlineUi(), time) { Unseen = true };
        bool running = true;
        var asked = new List<string>();
        desk.TurnRunningAsync = (session, _) =>
        {
            asked.Add(session);
            return Task.FromResult(running);
        };
        var browser = new FakeBrowser();
        desk.Show(browser);
        Assert.Null((await desk.RunAsync(Open("r1"), Ct)).Refusal);
        PreviewAnswerBody before = await desk.RunAsync(new PreviewRequestBody("r0", Session, PreviewActions.Text, TimeoutMs: 10_000), Ct);
        Assert.DoesNotContain(PreviewDesk.WokenNote, before.Text ?? string.Empty, StringComparison.Ordinal);

        // Just short of the idle time nothing is asked; at it, the turn still runs and the page is kept.
        time.Advance(PreviewDesk.IdleTime - TimeSpan.FromSeconds(1));
        Assert.Empty(asked);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal((1, 0, false), (asked.Count, browser.Unloads, desk.Asleep));

        // The turn ended: an idle time later the page is let go, once.
        running = false;
        time.Advance(PreviewDesk.IdleTime);
        Assert.Equal((Session.ToString(), 1, true), (asked[^1], browser.Unloads, desk.Asleep));
        time.Advance(PreviewDesk.IdleTime * 3);
        Assert.Equal(1, browser.Unloads);

        // The chat's next read loads the same page again first, then reads it, and the model is told first that the page's state is gone.
        PreviewAnswerBody woken = await desk.RunAsync(new PreviewRequestBody("r2", Session, PreviewActions.Text, TimeoutMs: 10_000), Ct);
        Assert.Null(woken.Refusal);
        Assert.StartsWith(PreviewDesk.WokenNote + "\n", woken.Text, StringComparison.Ordinal);
        Assert.Equal("note: this page had been let go while no turn ran and was loaded again before this action; what was on it before (clicks, typed text, script state) is gone.", PreviewDesk.WokenNote);
        Assert.Equal([new Uri(Origin + "/game/index.html"), new Uri(Origin + "/game/index.html")], browser.Loaded);
        Assert.False(desk.Asleep);

        // The read after it is answered as before, without the note.
        PreviewAnswerBody after = await desk.RunAsync(new PreviewRequestBody("r3", Session, PreviewActions.Text, TimeoutMs: 10_000), Ct);
        Assert.Equal(before.Text, after.Text);
    }

    [Fact]
    public async Task An_action_within_the_idle_time_keeps_the_page_and_a_pane_the_owner_can_see_is_never_let_go()
    {
        FakeTimeProvider time = TestClock.Create();
        var unseen = new PreviewDesk(new InlineUi(), time) { Unseen = true, TurnRunningAsync = static (_, _) => Task.FromResult(false) };
        var seen = new PreviewDesk(new InlineUi(), time) { TurnRunningAsync = static (_, _) => Task.FromResult(false) };
        var hidden = new FakeBrowser();
        var shown = new FakeBrowser();
        unseen.Show(hidden);
        seen.Show(shown);
        await unseen.RunAsync(Open("r1"), Ct);
        await seen.RunAsync(Open("r1"), Ct);

        time.Advance(PreviewDesk.IdleTime - TimeSpan.FromSeconds(1));
        await unseen.RunAsync(new PreviewRequestBody("r2", Session, PreviewActions.Console, TimeoutMs: 10_000), Ct);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(0, hidden.Unloads);
        time.Advance(PreviewDesk.IdleTime);
        Assert.Equal(1, hidden.Unloads);

        time.Advance(PreviewDesk.IdleTime * 10);
        Assert.Equal((0, false, true), (shown.Unloads, seen.Asleep, seen.Page.IsOpen));
    }

    private static PreviewRequestBody Open(string id) =>
        new(id, Session, PreviewActions.Open, Origin + "/game/index.html", Origin, Name: "game/index.html", TimeoutMs: 20_000, Key: "k3y");
}
