using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Pictures of the Plans tab for the owner's review (2026-12-11): a plan drafted in the journal through a real Host, with seven named
/// steps (one long) and two decisions, accepted, then worked: S1's check passes, S3's fails, and a revision cancels S4 with its reason,
/// making version 2. Dark then light, in a wide window and in the narrowest the app allows, at the interface's 100 %. Each capture is taken holding the machine-wide mutex <c>AG1-UiRig</c>. Kept in
/// <c>artifacts/plan-tab</c>, which git ignores.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class PlanTabReviewTests
{
    private const string Add = """{"op":"add","items":[""" +
        """{"text":"Read the notes and list the dated headings.","produces":["index.txt"],"check":"findstr 2026 index.txt"},""" +
        """{"text":"Sort the notes newest first, keeping each note's body exactly as written and moving undated notes to the end under their own heading so nothing is guessed.","produces":["NOTES.md"],"check":"node check-order.js","after":["S1"]},""" +
        """{"text":"Write the five-line summary at the top.","produces":["NOTES.md"],"check":"node check-summary.js","after":["S2"]},""" +
        """{"text":"Move the archive into its own file.","produces":["ARCHIVE.md"],"check":"findstr Archive ARCHIVE.md","after":["S2"]},""" +
        """{"text":"Add the date checker to the tests.","produces":["tests/dates.test.js"],"check":"node --test tests","after":["S2"]},""" +
        """{"text":"Run the tests.","produces":["NOTES.md"],"check":"node --test tests","after":["S3","S5"]},""" +
        """{"text":"Note the change in the changelog.","produces":["CHANGELOG.md"],"check":"findstr Notes CHANGELOG.md","after":["S6"]}]}""";

    private const string Cancel = """{"op":"cancel","id":"S4","reason":"The archive stays in NOTES.md, where the owner keeps it."}""";

    private const string DecideShape = """{"op":"decide","text":"A note's date is its heading, as ## YYYY-MM-DD."}""";

    private const string DecideUndated = """{"op":"decide","text":"Undated notes go last, under Undated, in the order they were found."}""";

    private const string Submit = """{"op":"submit","title":"Sort the notes by date"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Pictures => Path.Combine(RepositoryPaths.Root, "artifacts", "plan-tab");

    [Theory]
    [InlineData(nameof(ThemeChoice.Graphite), 1800)]
    [InlineData(nameof(ThemeChoice.Light), 1800)]
    [InlineData(nameof(ThemeChoice.Graphite), 0)]
    [InlineData(nameof(ThemeChoice.Light), 0)]
    public async Task The_plans_tab_drawn_for_the_owners_review(string theme, int width)
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await host.ApproveEverythingAsync();
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            ModelScript.Call(("p1", "submit_plan", Add)),
            ModelScript.Call(("p3", "submit_plan", DecideShape)),
            ModelScript.Call(("p4", "submit_plan", DecideUndated)),
            ModelScript.Call(("p5", "submit_plan", Submit)),
            ModelScript.Call(("w1", "write", """{"path":"index.txt","content":"## 2026-11-02\n","expectedSha256":"absent"}""")),
            ModelScript.Call(("k1", "shell", """{"command":"findstr 2026 index.txt"}""")),
            ModelScript.Call(("p2", "submit_plan", Cancel)),
            ModelScript.Call(("k3", "shell", """{"command":"node check-summary.js"}""")),
            // This plan is still in progress. Supply the three text-only follow-ups at which the goal driver yields.
            ModelScript.Say("Working."),
            ModelScript.Say("The index includes the 2026 heading."),
            ModelScript.Say("The archive stays with the notes."),
            ModelScript.Say("The summary still needs a passing check.")));
        await host.StartGoalAsync(session, "Sort the notes by date", planFirst: true);

        string file = DisplayPreferences.FileIn(host.Options.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, $"window=20,20,1800,1125,False\ntheme={theme}\n", Ct);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        (await app.ElementAsync("session.title", Ct)).Invoke();
        (await app.ElementAsync("session.record", Ct)).Invoke();
        (await app.ElementAsync("details.tab.plans", Ct)).Select();
        try
        {
            IReadOnlyList<Element> plans = await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("details.plan.pln_", StringComparison.Ordinal)), "the plan's row", Ct);
            plans.First(static element => element.AutomationId.StartsWith("details.plan.pln_", StringComparison.Ordinal)).Invoke();
            await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("Version 2, revised: ", StringComparison.Ordinal)), "the plan's revised text", Ct);
            if (width == 0)
            {
                // Width 0 is the narrowest window the app allows: asked for 200 wide, it keeps its own minimum (640 at 100 %).
                Assert.True(UiNative.SetWindowPos(app.Window.CurrentNativeWindowHandle, HWND.Null, 0, 0, 200, 1125, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER));
                await app.UntilAsync(visible => app.Window.CurrentBoundingRectangle.right - app.Window.CurrentBoundingRectangle.left <= 700 && !visible.Any(static element => string.Equals(element.AutomationId, "sidebar.settings", StringComparison.Ordinal)), "the narrowest window", Ct);
            }
        }
        catch (TimeoutException)
        {
            Keep(app, "failed");
            await File.WriteAllLinesAsync(Path.Combine(Pictures, "failed.txt"), Element.Visible(app.Uia, app.Window).Select(static element => $"{element.ControlType} '{element.AutomationId}' '{element.Name}'"), Ct);
            throw;
        }

        string tone = string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";
        string size = width == 0 ? "narrowest" : "wide";
        Keep(app, $"01-plan-top-{size}-{tone}");

        // The decisions are below the steps: the record is scrolled to its end, as a person would.
        Element views = await app.ElementAsync("record.views", Ct);
        if (views.Native.GetCurrentPattern(Windows.Win32.UI.Accessibility.UIA_PATTERN_ID.UIA_ScrollPatternId) is Windows.Win32.UI.Accessibility.IUIAutomationScrollPattern scroll && scroll.CurrentVerticallyScrollable != 0)
        {
            scroll.SetScrollPercent(-1, 100);
        }

        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("D2: Undated notes", StringComparison.Ordinal)), "the decisions", Ct);
        Keep(app, $"02-plan-end-{size}-{tone}");
    }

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
