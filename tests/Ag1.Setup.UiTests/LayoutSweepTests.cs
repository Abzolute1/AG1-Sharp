using System.Globalization;
using System.Text;
using Ag1.Desktop.UiTests.Support;
using Ag1.Setup.UiTests.Support;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Setup.UiTests;

/// <summary>
/// Nothing is ever cut off: every state of the window at 100, 125, 150, 175 and 200 %, with an installation folder of 200 characters and a
/// failure's reason of 600, checked two ways. By UI Automation, no element's box leaves the window, and none in the body leaves the
/// body's view (the reason's own scrolling box excepted for the reason inside it). By the window itself (<c>layout.txt</c>, written only
/// in a sandbox), no text needs more room than it has without an ellipsis to say so, and the body's content is no taller than its view.
/// Each state is also kept as a picture in <c>artifacts/installer/sweep/&lt;scale&gt;</c>.
/// </summary>
[Collection(SetupRig.Name)]
public sealed class LayoutSweepTests
{
    private const int PathLength = 200;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<double> Scales() => [1, 1.25, 1.5, 1.75, 2];

    [Theory]
    [MemberData(nameof(Scales))]
    public async Task Every_state_fits_at_every_scale_with_a_long_folder_and_a_long_reason(double scale)
    {
        var look = new Look("dark", scale);
        var faults = new List<string>();

        // A first install: the welcome, under way, done.
        RigSandbox sandbox = RigSandbox.CreateLong("sweep-" + look.Name + "-install-", PathLength);
        Assert.Equal(PathLength, sandbox.InstallDirectory.Length);
        using (var go = new EventWaitHandle(false, EventResetMode.ManualReset, GoName(scale, "install")))
        {
            await using SetupProcess setup = await FullSizeAsync(sandbox, look.Settings(("HOLD", "CopyFiles:120"), ("GO", GoName(scale, "install"))), scale);
            await setup.PageAsync("Install AG1 Sharp", Ct);
            await CheckAsync(setup, sandbox, look, "welcome", faults);
            (await setup.ElementAsync("setup.primary", Ct)).Invoke();
            await setup.NamedAsync("setup.step.CopyFiles.detail", static words => words.StartsWith("120 of ", StringComparison.Ordinal), Ct);
            await CheckAsync(setup, sandbox, look, "installing", faults);
            go.Set();
            await setup.PageAsync("AG1 Sharp is installed", Ct);
            await CheckAsync(setup, sandbox, look, "done", faults);
        }

        // An update held by running programs, then under way, then cancelled.
        sandbox = RigSandbox.CreateLong("sweep-" + look.Name + "-update-", PathLength);
        sandbox.InstallEarlier();
        sandbox.Running("ag1s-host.exe (process 4120)", "ag1s-desktop.exe (process 5532)", "ag1s-toolhost.exe (process 6604)");
        using (var go = new EventWaitHandle(false, EventResetMode.ManualReset, GoName(scale, "update")))
        {
            await using SetupProcess setup = await FullSizeAsync(sandbox, look.Settings(("HOLD", "CopyFiles:120"), ("GO", GoName(scale, "update"))), scale);
            await setup.NamedAsync("setup.primary", static words => string.Equals(words, "Try again", StringComparison.Ordinal), Ct);
            await CheckAsync(setup, sandbox, look, "welcome-running", faults);
            sandbox.Running();
            (await setup.ElementAsync("setup.primary", Ct)).Invoke();
            await setup.NamedAsync("setup.primary", static words => string.Equals(words, "Update", StringComparison.Ordinal), Ct);
            await CheckAsync(setup, sandbox, look, "welcome-update", faults);
            (await setup.ElementAsync("setup.primary", Ct)).Invoke();
            await setup.NamedAsync("setup.step.CopyFiles.detail", static words => words.StartsWith("120 of ", StringComparison.Ordinal), Ct);
            await CheckAsync(setup, sandbox, look, "updating", faults);
            (await setup.ElementAsync("setup.cancel", Ct)).Invoke();
            go.Set();
            await setup.PageAsync("Setup was cancelled", Ct);
            await CheckAsync(setup, sandbox, look, "update-cancelled", faults);
        }

        // Each failure: a reason of 600 characters, an older Windows, the shortcut alone missing.
        foreach ((string state, string fail) in new[] { ("failed-long", "long"), ("failed-shortcut", "shortcut") })
        {
            sandbox = RigSandbox.CreateLong("sweep-" + look.Name + "-" + fail + "-", PathLength);
            await using SetupProcess setup = await FullSizeAsync(sandbox, look.Settings(("FAIL", fail)), scale);
            (await setup.ElementAsync("setup.primary", Ct)).Invoke();
            await setup.PageAsync("Setup could not finish", Ct);
            await CheckAsync(setup, sandbox, look, state, faults);
        }

        sandbox = RigSandbox.CreateLong("sweep-" + look.Name + "-blocked-", PathLength);
        await using (SetupProcess setup = await FullSizeAsync(sandbox, look.Settings(("FAIL", "windows")), scale))
        {
            await setup.ElementAsync("setup.blocker", Ct);
            await CheckAsync(setup, sandbox, look, "welcome-blocked", faults);
        }

        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    // Measure the full 920 x 600 design at every scale, even on a smaller runner. SmallScreenTests
    // exercises the separate case where the work area constrains the installer and the body scrolls.
    private static async Task<SetupProcess> FullSizeAsync(RigSandbox sandbox, IReadOnlyDictionary<string, string> settings, double scale)
    {
        SetupProcess setup = await SetupProcess.LaunchAsync(sandbox, settings, Ct);
        try
        {
            HWND handle = setup.Window.CurrentNativeWindowHandle;
            int width = (int)Math.Round(920 * scale);
            int height = (int)Math.Round(600 * scale);
            Assert.True(UiNative.GetClientRect(handle, out RECT client));
            if (client.right != width || client.bottom != height)
            {
                Assert.True(UiNative.GetWindowRect(handle, out RECT outer));
                // Windows normally caps the tracked size at the monitor. This one sandbox window
                // is measured on its entire surface, including the part beyond the test display.
                Assert.True(UiNative.SetWindowPos(handle, HWND.Null, 0, 0, width + outer.right - outer.left - client.right,
                    height + outer.bottom - outer.top - client.bottom, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));
                Assert.True(UiNative.GetClientRect(handle, out RECT sized));
                Assert.True(sized.right == width && sized.bottom == height, $"Expected {width} x {height}, measured {sized.right} x {sized.bottom}, from {client.right} x {client.bottom}.");
            }

            return setup;
        }
        catch
        {
            await setup.DisposeAsync();
            throw;
        }
    }

    private static string GoName(double scale, string run) =>
        string.Create(CultureInfo.InvariantCulture, $"AG1-SetupSweep-{Environment.ProcessId}-{scale * 100:0}-{run}");

    /// <summary>Pictures the state once still, then adds what is cut off in it to <paramref name="faults"/>.</summary>
    private static async Task CheckAsync(SetupProcess setup, RigSandbox sandbox, Look look, string state, List<string> faults)
    {
        string heading = (await setup.ElementAsync("setup.heading", Ct)).Name;
        setup.Keep(Path.Combine(RigSandbox.Pictures, "sweep", look.Name, state + ".png"));

        // The window's own report, once it is of this page.
        string report = await setup.Uia.UntilAsync(
            () => File.Exists(sandbox.LayoutFile) && File.ReadAllText(sandbox.LayoutFile) is { } text && text.StartsWith("page " + heading + "\n", StringComparison.Ordinal) ? text : null,
            TimeSpan.FromSeconds(10),
            "the window's layout report of '" + heading + "'",
            Ct);
        foreach (string line in report.Split('\n').Skip(1).Where(static line => line.Length > 0))
        {
            faults.Add($"{look.Name} {state}: {line}");
        }

        foreach (string outside in Outside(setup, (await setup.ElementAsync("setup.body", Ct)).Native))
        {
            faults.Add($"{look.Name} {state}: {outside}");
        }
    }

    /// <summary>Each element whose box leaves the window, or, in the body, the body's view.</summary>
    private static List<string> Outside(SetupProcess setup, IUIAutomationElement body)
    {
        IUIAutomation automation = setup.Uia.Automation;
        IUIAutomationElement? box = Element.Find(setup.Uia, setup.Window, "setup.reasonbox")?.Native;
        RECT window = setup.Window.CurrentBoundingRectangle;
        RECT view = body.CurrentBoundingRectangle;
        List<IUIAutomationElement> inBody = All(automation, body);
        List<IUIAutomationElement> inBox = box is null ? [] : All(automation, box);
        var outside = new List<string>();
        foreach (IUIAutomationElement element in All(automation, setup.Window))
        {
            RECT bounds;
            try
            {
                bounds = element.CurrentBoundingRectangle;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                continue;
            }

            if (bounds.right <= bounds.left || bounds.bottom <= bounds.top || inBox.Exists(inner => automation.CompareElements(inner, element)))
            {
                continue;
            }

            bool shownInBody = inBody.Exists(inner => automation.CompareElements(inner, element));
            if (!Within(bounds, shownInBody ? view : window))
            {
                outside.Add($"{Describe(element)} at {Show(bounds)} leaves {(shownInBody ? "the body's view" : "the window")} {Show(shownInBody ? view : window)}");
            }
        }

        return outside;
    }

    private static List<IUIAutomationElement> All(IUIAutomation automation, IUIAutomationElement root)
    {
        IUIAutomationElementArray found = root.FindAll(TreeScope.TreeScope_Descendants, automation.CreateTrueCondition());
        var all = new List<IUIAutomationElement>(found.Length);
        for (int index = 0; index < found.Length; index++)
        {
            all.Add(found.GetElement(index));
        }

        return all;
    }

    private static bool Within(RECT inner, RECT outer) =>
        inner.left >= outer.left - 1 && inner.top >= outer.top - 1 && inner.right <= outer.right + 1 && inner.bottom <= outer.bottom + 1;

    private static string Show(RECT rect) => string.Create(CultureInfo.InvariantCulture, $"({rect.left},{rect.top})-({rect.right},{rect.bottom})");

    private static string Describe(IUIAutomationElement element)
    {
        var words = new StringBuilder();
        Element read = Element.Of(element);
        words.Append(string.IsNullOrEmpty(read.AutomationId) ? read.ControlType.ToString() : read.AutomationId);
        string name = read.Name.Length > 40 ? read.Name[..40] + "…" : read.Name;
        return words.Append(" \"").Append(name.Replace('\n', ' ')).Append('"').ToString();
    }
}
