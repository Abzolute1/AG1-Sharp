using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Desktop.UiTests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.UiTests.Shell;

/// <summary>
/// A goal from the composer in an unseen window against a real Host (plan revisions 165 and 171, rows D-P8-87 and D-P8-93), driven only
/// through UI Automation's patterns: Goal options under the access menu picks the Long budget and arms Goal, the message sent is the
/// goal, and the tracker's expandable row above the input shows the objective, the state in words, the turn it is on and the budgets against the Long
/// numbers; the harness carries the goal through its turns until the model has answered three times without doing anything, and the
/// tracker's own Cancel, asked in place, ends it.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class GoalUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IReadOnlyList<ModelEvent> Say(string text) => [new TextDelta(text), new Usage(Input: 120, Output: 30), new Stop(StopReason.EndTurn)];

    [Fact]
    public async Task A_goal_chosen_in_the_composer_is_tracked_and_cancelled_above_the_input()
    {
        // The unseen app is the owner it asks to be (OwnerApp): a goal is the owner's to start and to cancel.
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string session = await host.CreateSessionInAsync("goal-folder", DesktopHost.Script(Say("Working on it."), Say("Still on it."), Say("Nearly there.")));

        // The composer sends only for a chat with a model (as MenuScreenshotTests sets one up: a key kept, unchecked, in this offline
        // Host's own vault); the session's transcript still answers every request.
        TestClient owner = await host.OwnerClientAsync();
        _ = await owner.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", "sk-ant-evidence-0000000000"u8.ToArray()));
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("claude-sonnet-5-5", Ag1.Domain.Ids.SessionId.Parse(session), "high"));
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        await OwnerApp.OpenAsync(app, session, Ct);

        // Goal options, one click under Goal: the Long budget, then Goal for the next message.
        (await app.ElementAsync("composer.access", Ct)).Invoke();
        (await app.ElementAsync("composer.goal.options", Ct)).Invoke();
        (await app.ElementAsync("composer.goal.budget.long", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.goal.budget.long", StringComparison.Ordinal) && element.Name.EndsWith(", chosen", StringComparison.Ordinal)), "the Long budget chosen", Ct);
        (await app.ElementAsync("composer.goal.use", Ct)).Invoke();
        await app.UntilAsync(static visible => Shows(visible, "composer.access", static label => string.Equals(label, "Access: Goal", StringComparison.Ordinal)), "the next message armed as a goal", Ct);
        Element input = await app.ElementAsync("composer.input", Ct);
        input.SetValue("Tidy the notes");
        Assert.Equal("Tidy the notes", input.ValueText);
        (await app.ElementAsync("composer.send", Ct)).Invoke();

        Element summary;
        try
        {
            summary = await app.ElementAsync("composer.goal.status", Ct);
        }
        catch (TimeoutException exception)
        {
            GoalStatusBody state = await owner.CallAsync<GoalReadBody, GoalStatusBody>(UiMethods.GoalRead, new GoalReadBody(Ag1.Domain.Ids.SessionId.Parse(session)));
            string[] ids = [.. Element.Visible(app.Uia, app.Window)
                .Select(static element => element.AutomationId)
                .Where(static id => id.StartsWith("composer.", StringComparison.Ordinal) || id.StartsWith("details.", StringComparison.Ordinal) || id.StartsWith("approval.", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .Take(12)];
            string notice = Element.Find(app.Uia, app.Window, "conversation.notice")?.Name ?? "none";
            bool restored = string.Equals(input.ValueText, "Tidy the notes", StringComparison.Ordinal);
            string access = (await app.ElementAsync("composer.access", Ct)).Name;
            throw new TimeoutException($"Goal started={state.Goal is not null}, draft={restored}, access={access}, notice={notice}, controls={string.Join(' ', ids)}.", exception);
        }
        Assert.Contains("Tidy the notes", summary.Name, StringComparison.Ordinal);
        Assert.Null(Element.Find(app.Uia, app.Window, "details.pane"));
        Assert.Null(Element.Find(app.Uia, app.Window, "details.goal"));
        summary.Invoke();
        // The tracker's parts are drawn as the reads arrive; together they show the goal as it waits.
        await app.UntilAsync(static visible => Shows(visible, "details.goal.state", static name => string.Equals(name, "Waiting for you", StringComparison.Ordinal)), "the goal waiting after three bare answers", Ct);
        await app.UntilAsync(static visible => Shows(visible, "details.goal.objective", static name => string.Equals(name, "Tidy the notes", StringComparison.Ordinal)), "the objective", Ct);
        await app.UntilAsync(static visible => Shows(visible, "details.goal.state.line", static name => name.StartsWith("The model answered three times", StringComparison.Ordinal)), "why it waits", Ct);
        await app.UntilAsync(static visible => Shows(visible, "details.goal.budget", static name => name.StartsWith("Long budget", StringComparison.Ordinal) && name.EndsWith(" · turn 3", StringComparison.Ordinal)), "the budget's name and the turn", Ct);
        await app.UntilAsync(static visible => Shows(visible, "details.goal.budget.requests", static name => name.StartsWith("Requests: 3 of 900", StringComparison.Ordinal)), "the requests against the Long budget", Ct);
        await app.UntilAsync(static visible => Shows(visible, "details.goal.budget.time", static name => name.Contains(" of 10 h", StringComparison.Ordinal)), "the time against the Long budget", Ct);

        // The harness's own turns are its quiet lines in the conversation, never shown as the owner's message (plan revision 171).
        IReadOnlyList<Element> conversation = await app.UntilAsync(
            static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.continued.", StringComparison.Ordinal) && element.Name.StartsWith("Goal continued, turn 3", StringComparison.Ordinal)),
            "the harness's third turn as its line",
            Ct);
        Assert.Contains(conversation, static element => element.AutomationId.StartsWith("conversation.continued.", StringComparison.Ordinal) && element.Name.StartsWith("Goal continued, turn 2", StringComparison.Ordinal));
        Assert.DoesNotContain(conversation, static element => element.AutomationId.StartsWith("conversation.prompt.", StringComparison.Ordinal) && element.Name.Contains("From the harness", StringComparison.Ordinal));

        // Cancel asks in place; the goal ends and says so.
        (await app.ElementAsync("details.goal.cancel", Ct)).Invoke();
        (await app.ElementAsync("details.goal.cancel.confirm", Ct)).Invoke();
        await app.UntilAsync(static visible => Shows(visible, "details.goal.state", static name => string.Equals(name, "Cancelled", StringComparison.Ordinal)), "the goal cancelled", Ct);
    }

    /// <summary>Whether an element with <paramref name="automationId"/> is shown with a name that <paramref name="named"/> holds of.</summary>
    private static bool Shows(IReadOnlyList<Element> visible, string automationId, Func<string, bool> named) =>
        visible.Any(element => string.Equals(element.AutomationId, automationId, StringComparison.Ordinal) && named(element.Name));
}
