using System.Runtime.CompilerServices;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Testing;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Pictures of skills in the desktop for the owner's review (skills of 2026-12-10), in the dark and the light theme, against a scripted
/// Host: the open-book line under a message that started a skill; the composer's <c>/</c> menu as a <c>/</c> is typed and as a name is
/// begun; Settings → Skills with a bundled skill as shipped, one not as shipped, a store skill turned off and a project's skill. On the way
/// it checks what a picture cannot: the menu never takes the keyboard from the message box, it closes once the message is more than a
/// name begun, and a bundled skill that is not as shipped has no switch. Kept in <c>artifacts/skills</c>, which git ignores.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SkillsReviewTests
{
    private static readonly TurnId Started = TurnId.Parse("trn_000000000000000000000000000000b1");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Pictures => Path.Combine(RepositoryPaths.Root, "artifacts", "skills");

    private static SkillListBody Listed => new(
        [
            new("code-to-video", "Makes a short video (10 to 60 seconds) as code, every frame drawn by a JavaScript function on a canvas, with a storyboard, tests and a look at the frames before it is called done.", SkillMethods.Enabled, SkillMethods.Bundled, true, true, "what the film is about, and how long", Note: "served as AG1 shipped it"),
            new("frontend-design", "Designs a page or a component to a clear visual direction before writing its code, then checks it in the browser.", SkillMethods.Changed, SkillMethods.Bundled, true, true, ChangedFiles: ["SKILL.md (changed)"], Note: "its folder is not as AG1 shipped it (SKILL.md (changed)); reinstall AG1 to have it again"),
            new("release-notes", "Writes release notes from the commits since the last tag, grouped by what users notice.", SkillMethods.Disabled, "ag1", true, true),
            new("strengthen-tests", "Strengthens a JavaScript project's tests until the strength check passes, one test for each change the check says the tests did not notice.", SkillMethods.Enabled, SkillMethods.Bundled, true, true, Note: "served as AG1 shipped it"),
            new("team-style", "Our house style for pull request descriptions.", SkillMethods.Enabled, "project", true, true),
        ],
        "C:\\Users\\owner\\AppData\\Local\\AG1Sharp\\data\\skills");

    [Theory]
    [InlineData(nameof(ThemeChoice.Graphite))]
    [InlineData(nameof(ThemeChoice.Light))]
    public async Task Skills_drawn_for_the_owners_review(string theme)
    {
        string tone = string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        var read = new StrongBox<ConversationBody>(Read());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.SessionList, new SessionListBody([.. scene.Sessions().Select(session => session.SessionId == scene.Tidy ? session with { Run = SessionRunStates.Idle, Busy = false, AgentsRunning = 0 } : session)]))
                .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Volatile.Read(ref read.Value!))
                .Answer<TaskReadBody, TaskBody>(UiMethods.TaskRead, _ => new TaskBody([], []))
                .Answer(SkillMethods.List, Listed);
        });
        string file = DisplayPreferences.FileIn(host.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "window=20,20,1800,1125,False\ntheme=" + theme + "\n", Ct);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);

        // 1: the open-book line under the message that started the skill.
        await SessionBoardTests.Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            await app.ElementAsync("conversation.skills." + TypedId.Format(Started), Ct);
        });
        Assert.Equal("Using skill code-to-video", (await app.ElementAsync("conversation.skills." + TypedId.Format(Started), Ct)).Name);
        Keep(app, $"01-skill-line-{tone}");

        // 2 and 3: the / menu as a / is typed, then as a name is begun; the keyboard stays in the message box.
        Element input = await app.ElementAsync("composer.input", Ct);
        input.Focus();
        input.SetValue("/");
        await app.ElementAsync("composer.slash.code-to-video", Ct);
        await app.ElementAsync("composer.slash.team-style", Ct);
        Assert.Null(Element.Find(app.Uia, app.Window, "composer.slash.release-notes"));
        Assert.Null(Element.Find(app.Uia, app.Window, "composer.slash.frontend-design"));
        Assert.True(input.HasKeyboardFocus, "The menu took the keyboard from the message box; it is on " + Focused(app));
        Keep(app, $"02-slash-menu-{tone}");
        input.SetValue("/st");
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.slash.strengthen-tests", StringComparison.Ordinal))
            && !visible.Any(static element => string.Equals(element.AutomationId, "composer.slash.code-to-video", StringComparison.Ordinal)), "the menu narrowed to /st", Ct);
        Keep(app, $"03-slash-menu-narrowed-{tone}");
        input.SetValue("/st please");
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "composer.slash", StringComparison.Ordinal)), "the menu closed", Ct);
        input.SetValue(string.Empty);

        // 4: Settings → Skills.
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.topic.skills", Ct)).Invoke();
        await app.ElementAsync("skills.row.bundled.code-to-video", Ct);
        Assert.NotNull(Element.Find(app.Uia, app.Window, "skills.switch.bundled.code-to-video"));
        Assert.Null(Element.Find(app.Uia, app.Window, "skills.switch.bundled.frontend-design"));
        Assert.NotNull(Element.Find(app.Uia, app.Window, "skills.switch.ag1.release-notes"));
        Keep(app, $"04-skills-page-{tone}");
    }

    private static ConversationBody Read() => new(
        [
            new ConversationTurnBody(
                Started,
                100,
                "/code-to-video a 20-second explainer of how a hash map works",
                PromptTruncated: false,
                [BoardScene.Answer(1, "I will storyboard it first: five shots, a bucket array filling up, one collision, and the lookup that finds the key again.")],
                Ag1.Contracts.Events.TurnOutcome.EndTurn,
                150,
                ElapsedMs: 9_000) { Skills = ["code-to-video"] },
        ],
        More: false);

    /// <summary>The automation id and name of the element that has the keyboard, for a failure's message.</summary>
    private static string Focused(DesktopApp app)
    {
        Windows.Win32.UI.Accessibility.IUIAutomationElement focused = app.Uia.Automation.GetFocusedElement();
        return "'" + focused.CurrentAutomationId.ToString() + "' (" + focused.CurrentName.ToString() + ", " + focused.CurrentClassName.ToString() + ")";
    }

    /// <summary>The whole window, as it draws itself, once still.</summary>
    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Pictures);
        capture.Save(Path.Combine(Pictures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
