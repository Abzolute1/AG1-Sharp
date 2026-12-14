using System.Runtime.CompilerServices;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Testing;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Pictures of the harness's offer to plan a large goal first (2026-12-11), dark then light: the card with its quiet line saying it comes
/// from AG1 and not the model, the card that can no longer start its goal (no buttons, one sentence), and the switch on Models.
/// Each capture is taken holding the machine-wide mutex <c>AG1-UiRig</c>, as the other rigs of the night do. Kept in
/// <c>artifacts/plan-offer</c>, which git ignores.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class PlanOfferReviewTests
{
    private const string Question = "This goal is large: plan it first?";
    private const string Explanation = "Its specification has 2410 lines. Plan first: the model reads it and drafts steps for you to accept before anything changes. Start now: it starts working at once.";

    private static readonly TurnId Asked = TurnId.Parse("trn_000000000000000000000000000000b2");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Pictures => Path.Combine(RepositoryPaths.Root, "artifacts", "plan-offer");

    [Theory]
    [InlineData(nameof(ThemeChoice.Graphite))]
    [InlineData(nameof(ThemeChoice.Light))]
    public async Task The_plan_offer_card_drawn_for_the_owners_review(string theme)
    {
        string tone = Tone(theme);
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        var read = new StrongBox<ConversationBody>(Read(scene, OfferStates.Open));
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.SessionList, new SessionListBody([.. scene.Sessions().Select(session => session.SessionId == scene.Tidy ? session with { Run = SessionRunStates.Idle, Busy = false, AgentsRunning = 0 } : session)]))
                .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Volatile.Read(ref read.Value!))
                .Answer<TaskReadBody, TaskBody>(UiMethods.TaskRead, _ => new TaskBody([], []));
        });
        await ThemeAsync(host.DataDirectory, theme);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);

        await SessionBoardTests.Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            await app.ElementAsync("conversation.offer." + TypedId.Format(Asked) + ".0", Ct);
        });
        if (Element.Find(app.Uia, app.Window, "conversation.jump") is { } jump)
        {
            jump.Invoke();
        }

        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Suggested by AG1, not by the model", StringComparison.Ordinal)), "the mark", Ct);
        Keep(app, $"01-card-from-ag1-{tone}");

        Volatile.Write(ref read.Value, Read(scene, OfferStates.Expired));
        await host.SendAsync(UiMethods.JournalEvent, new JournalEventBody(401, StreamId.ForSession(scene.Tidy).ToString(), 81, "turn.ended", 1, TimeProvider.System.GetUtcNow(), JsonDocument.Parse("{}").RootElement.Clone()));
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("This suggestion can no longer start its goal", StringComparison.Ordinal)), "the expired line", Ct);
        IReadOnlyList<Element> shown = Element.Visible(app.Uia, app.Window);
        Assert.DoesNotContain(shown, static element => element.Name.StartsWith("Reply: ", StringComparison.Ordinal));
        Keep(app, $"02-card-expired-{tone}");
    }

    [Theory]
    [InlineData(nameof(ThemeChoice.Graphite))]
    [InlineData(nameof(ThemeChoice.Light))]
    public async Task The_plan_offer_switch_in_Models_Defaults(string theme)
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(AgentMethods.Read, new SessionSettingsBody(4, 4));
        });
        await ThemeAsync(host.DataDirectory, theme);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, unseen: true, new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_DESKTOP_SAMPLES"] = "1" }, Ct);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.models", Ct)).Invoke();
        await app.ElementAsync("models.default", Ct);
        var scroll = (IUIAutomationScrollPattern)(await app.ElementAsync("settings.scroll", Ct)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        Element? toggle = null;
        bool past = false;
        for (int percent = 0; !past && percent <= 100; percent += 10)
        {
            // One step past the first where the switch is found, so that its whole row and its line are in the window.
            past = toggle is not null;
            if (scroll.CurrentVerticallyScrollable != 0)
            {
                scroll.SetScrollPercent(-1, percent);
                Still(app);
            }

            toggle ??= Element.Find(app.Uia, app.Window, "models.plan-offer");
        }

        Assert.NotNull(toggle);
        Assert.Equal("Offer to plan a large goal first", toggle.Name);
        Keep(app, $"03-settings-switch-{Tone(theme)}");
    }

    private static string Tone(string theme) => string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";

    private static async Task ThemeAsync(string dataDirectory, string theme)
    {
        string file = DisplayPreferences.FileIn(dataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "window=20,20,1800,1125,False\ntheme=" + theme + "\n", Ct);
    }

    /// <summary>The session: the owner's start of a large goal, whose turn carries the harness's card and no answer.</summary>
    private static ConversationBody Read(BoardScene scene, string state)
    {
        _ = scene;
        var offer = new ConversationOfferBody(Question, Explanation, ["Plan first", "Start now"], state, Origin: OfferOrigins.Harness);
        var turn = new ConversationTurnBody(Asked, 200, "Goal: Build what SPEC.md says\nSpecification: SPEC.md", PromptTruncated: false, [], TurnOutcome.EndTurn, 250 + (state.Length * 3), ElapsedMs: 900) { Offer = offer };
        return new ConversationBody([turn], More: false);
    }

    private static void Still(DesktopApp app) => _ = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));

    /// <summary>The whole window as it draws itself, once still, taken holding the rigs' mutex.</summary>
    private static void Keep(DesktopApp app, string name)
    {
        using var rig = new Mutex(initiallyOwned: false, "AG1-UiRig");
        bool held;
        try
        {
            held = rig.WaitOne(TimeSpan.FromMinutes(10));
        }
        catch (AbandonedMutexException)
        {
            // Another rig ended without letting go; this one holds it now.
            held = true;
        }

        Assert.True(held, "Another rig held AG1-UiRig for ten minutes.");

        try
        {
            WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
            Directory.CreateDirectory(Pictures);
            capture.Save(Path.Combine(Pictures, name + ".png"));
            Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
        }
        finally
        {
            rig.ReleaseMutex();
        }
    }
}
