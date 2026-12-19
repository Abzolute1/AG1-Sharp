using System.Globalization;
using System.Text;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>Window control, layout inspection and capture for the desktop visual tests.</summary>
internal static class PolishCapture
{
    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Root => Path.Combine(RepositoryPaths.Root, "artifacts", "ui-polish");

    private static string Stage => Environment.GetEnvironmentVariable("AG1_POLISH_STAGE") is { Length: > 0 } stage ? stage : "shot";

    /// <summary>The window sizes, in effective pixels: the smallest the app allows, its first size, and a large one.</summary>
    internal static readonly (string Name, int Width, int Height)[] Sizes =
    [
        ("min", 640, 480),
        ("default", 1280, 800),
        ("large", 1760, 1040),
    ];

    internal static async Task<DesktopApp> LaunchAsync(DesktopHost host, string theme, int scale, bool samples)
    {
        string file = DisplayPreferences.FileIn(host.Options.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, string.Create(CultureInfo.InvariantCulture, $"theme={theme}\nui.scale={scale}\n"), Ct);
        var environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_DESKTOP_FIRSTCHANCE"] = "1" };
        if (samples)
        {
            environment["AG1S_DESKTOP_SAMPLES"] = "1";
        }

        DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: true, environment, Ct);
        try
        {
            // Start at the review's default size so the sidebar fits even at 150% scale.
            Resize(app, Sizes[1]);
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", owner", StringComparison.Ordinal)), "the owner role", Ct);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// The skew the owner saw, measured: an opened key field starts on its provider's name (within a pixel) and shares its top and
    /// bottom edges with its Save button, and the Save button stays inside the window.
    /// </summary>
    internal static unsafe void KeyFieldLinesUp(DesktopApp app, string size)
    {
        Windows.Win32.UI.HiDpi.DPI_AWARENESS_CONTEXT previous = UiNative.SetThreadDpiAwarenessContext(new Windows.Win32.UI.HiDpi.DPI_AWARENESS_CONTEXT((void*)-4));
        try
        {
            double pixel = UiNative.GetDpiForWindow(app.Window.CurrentNativeWindowHandle) is var value and > 0 ? value / 96.0 : 1.0;
            RECT window = app.Window.CurrentBoundingRectangle;
            RECT field = Find(app, UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, "secrets.provider.openai.value").CurrentBoundingRectangle;
            RECT save = Find(app, UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, "secrets.provider.openai.save").CurrentBoundingRectangle;
            IUIAutomationElementArray names = app.Window.FindAll(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_NamePropertyId, "OpenAI"));
            RECT? name = null;
            for (int i = 0; i < names.Length; i++)
            {
                RECT at = names.GetElement(i).CurrentBoundingRectangle;
                if (at.bottom <= field.top && (name is null || at.top > name.Value.top))
                {
                    name = at;
                }
            }

            Assert.True(name is not null, size + ": the provider's name above its field");
            Assert.True(Math.Abs(field.left - name.Value.left) <= pixel, string.Create(CultureInfo.InvariantCulture, $"{size}: the key field starts {(field.left - name.Value.left) / pixel:0.#} px from the provider's name"));
            Assert.True(Math.Abs(field.top - save.top) <= pixel && Math.Abs(field.bottom - save.bottom) <= pixel, string.Create(CultureInfo.InvariantCulture, $"{size}: the key field is {(field.bottom - field.top) / pixel:0.#} px tall beside a {(save.bottom - save.top) / pixel:0.#} px button"));
            Assert.True(save.right <= window.right, size + ": Save key stands past the window's edge");
        }
        finally
        {
            UiNative.SetThreadDpiAwarenessContext(previous);
        }
    }

    /// <summary>
    /// The access menu pictured open, then closed through its own way to Settings, scrolled to as a person would where the menu is taller
    /// than the room above the composer (150 % at the default window); a picture is kept when it does not open.
    /// </summary>
    internal static async Task AccessMenuAsync(DesktopApp app, string theme, int scale)
    {
        (await app.ElementAsync("composer.access", Ct)).Invoke();
        Element settings;
        try
        {
            await app.ElementAsync("composer.access.standard", Ct);
            Keep(app, "menu-access", theme, Sizes[1].Name, scale);
            settings = await RevealAsync(app, "composer.access.settings");
        }
        catch (TimeoutException)
        {
            Keep(app, "menu-access", theme, "failed", scale);
            throw;
        }

        settings.Invoke();
        await app.ElementAsync("settings.title", Ct);
        (await app.ElementAsync("settings.back", Ct)).Invoke();
    }

    /// <summary>
    /// Text squeezed past reading, measured: a text block of the Settings page (read in its scroller: the column inside has no automation
    /// peer) that shows more than twelve characters and runs onto a second line is at least twelve characters of its own font wide (a
    /// character taken as half the font's size, the interface's scale applied). A page laid out a word or a letter a line fails here,
    /// wherever it is on the page, scrolled to or not; a short line that shows all its words on one line does not.
    /// </summary>
    internal static unsafe List<string> Squeezed(DesktopApp app, string page, string size, int scale)
    {
        const int Characters = 12;
        var found = new List<string>();
        Windows.Win32.UI.HiDpi.DPI_AWARENESS_CONTEXT previous = UiNative.SetThreadDpiAwarenessContext(new Windows.Win32.UI.HiDpi.DPI_AWARENESS_CONTEXT((void*)-4));
        try
        {
            double pixel = UiNative.GetDpiForWindow(app.Window.CurrentNativeWindowHandle) is var value and > 0 ? value / 96.0 : 1.0;
            IUIAutomationElement content = Find(app, UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, "settings.scroll");
            IUIAutomationElementArray texts = content.FindAll(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ControlTypePropertyId, (int)UIA_CONTROLTYPE_ID.UIA_TextControlTypeId));
            for (int i = 0; i < texts.Length; i++)
            {
                IUIAutomationElement text = texts.GetElement(i);
                (string words, double fontSize) = Shown(text);
                RECT at = text.CurrentBoundingRectangle;
                if (words.Trim().Length <= Characters || at.right <= at.left)
                {
                    continue;
                }

                double least = Characters * fontSize * 0.5 * scale / 100.0;
                double width = (at.right - at.left) / pixel;
                bool wraps = (at.bottom - at.top) / pixel > 1.8 * fontSize * scale / 100.0;
                if (width < least && wraps)
                {
                    found.Add(string.Create(CultureInfo.InvariantCulture, $"{page} {size} {scale}%: \"{words[..Math.Min(40, words.Length)]}\" is {width:0} px wide, under twelve characters ({least:0} px)"));
                }
            }
        }
        finally
        {
            UiNative.SetThreadDpiAwarenessContext(previous);
        }

        return found;
    }

    /// <summary>
    /// The words a text block shows and its font size in the interface's own pixels, as its text pattern reports them: its name may be
    /// longer (a number's name says what it counts). Without a pattern, its name and the usual 13 px.
    /// </summary>
    private static (string Words, double FontSize) Shown(IUIAutomationElement text)
    {
        string name = text.CurrentName.ToString() ?? string.Empty;
        try
        {
            if (text.GetCurrentPattern(UIA_PATTERN_ID.UIA_TextPatternId) is IUIAutomationTextPattern pattern)
            {
                IUIAutomationTextRange range = pattern.DocumentRange;
                double size = range.GetAttributeValue(UIA_TEXTATTRIBUTE_ID.UIA_FontSizeAttributeId) is double points and > 0 ? points * 96.0 / 72.0 : 13;
                return (range.GetText(-1).ToString() ?? name, size);
            }
        }
        catch (Exception unreadable) when (unreadable is InvalidCastException or System.Runtime.InteropServices.COMException)
        {
            // No text pattern: the name and the usual size are taken.
        }

        return (name, 13);
    }

    private static IUIAutomationElement Find(DesktopApp app, UIA_PROPERTY_ID property, string value) =>
        app.Window.FindFirst(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreatePropertyCondition(property, value)) ?? throw new InvalidOperationException(value + " is not in the window");

    /// <summary>Scrolls to an element for a picture, as far as the page goes: at a small window it may stay partly hidden.</summary>
    internal static async Task ScrollToAsync(DesktopApp app, string automationId)
    {
        if (app.Window.FindFirst(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, automationId)) is not { } found)
        {
            return;
        }

        try
        {
            ((IUIAutomationScrollItemPattern)found.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollItemPatternId)).ScrollIntoView();
        }
        catch (Exception unscrollable) when (unscrollable is InvalidCastException or NullReferenceException or System.Runtime.InteropServices.COMException)
        {
            // Not in a scrolling view: it is shown as it is.
        }

        // The picture is taken once the element is at rest: where it was a whole quiet interval ago, looked at again at every automation
        // event in between. A resize or a scroll that is still moving it starts the interval again, a bounded number of times. Nothing
        // sleeps on the wall clock (the source rule): the wait is for the element to have stopped.
        try
        {
            (int Left, int Top, int Right, int Bottom) at = Place(found);
            for (int moves = 0; moves < 10; moves++)
            {
                (int Left, int Top, int Right, int Bottom) before = at;
                at = ((int Left, int Top, int Right, int Bottom))await app.Uia.UntilAsync<object>(
                    () => Place(found) is var now && now != before ? now : null,
                    TimeSpan.FromMilliseconds(300),
                    "'" + automationId + "' to move again",
                    Ct);
            }
        }
        catch (TimeoutException)
        {
            // It did not move for the whole interval: at rest.
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // The element was rebuilt while it was watched: pictured as the page is.
        }
    }

    /// <summary>Where an element is on the screen now.</summary>
    private static (int Left, int Top, int Right, int Bottom) Place(IUIAutomationElement element)
    {
        Windows.Win32.Foundation.RECT box = element.CurrentBoundingRectangle;
        return (box.left, box.top, box.right, box.bottom);
    }

    /// <summary>The element <paramref name="automationId"/>, scrolled into view first when it is in the tree but off screen.</summary>
    internal static async Task<Element> RevealAsync(DesktopApp app, string automationId)
    {
        // Scrolled to and looked for again until shown: a list that rebuilds after a save moves its rows while they are scrolled to.
        IUIAutomationCondition named = app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, automationId);
        IUIAutomationElement shown = await app.Uia.UntilAsync(
            () =>
            {
                IUIAutomationElement? found = app.Window.FindFirst(TreeScope.TreeScope_Descendants, named);
                if (found is null)
                {
                    return null;
                }

                try
                {
                    ((IUIAutomationScrollItemPattern)found.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollItemPatternId)).ScrollIntoView();
                }
                catch (Exception unscrollable) when (unscrollable is InvalidCastException or NullReferenceException or System.Runtime.InteropServices.COMException)
                {
                    // Not in a scrolling view: it is shown as it is.
                }

                return found.CurrentIsOffscreen ? null : found;
            },
            TimeSpan.FromSeconds(30),
            "'" + automationId + "' scrolled into view",
            Ct);
        return Element.Of(shown);
    }

    /// <summary>Copies the app's error log, if it wrote one, beside the pictures.</summary>
    internal static void KeepErrors(DesktopHost host, string theme, int scale)
    {
        string log = Path.Combine(host.Options.DataDirectory, "desktop", "errors.log");
        if (File.Exists(log))
        {
            Directory.CreateDirectory(Root);
            File.Copy(log, Path.Combine(Root, string.Create(CultureInfo.InvariantCulture, $"{Stage}-errors-{theme}-{scale}.log")), overwrite: true);
        }
    }

    internal static async Task WaitForHeadingAsync(DesktopApp app, string title)
    {
        var condition = app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, "settings.title");
        await app.Uia.UntilAsync(() => app.Window.FindFirst(TreeScope.TreeScope_Descendants, condition) is { } heading &&
            string.Equals(Element.Of(heading).Name, title, StringComparison.Ordinal) ? heading : null,
            TimeSpan.FromSeconds(30), "switch to " + title, Ct);
    }

    /// <summary>Opens a Settings page by its row, through the topics menu when a narrow window folds the list into it.</summary>
    internal static async Task OpenAsync(DesktopApp app, string entry) => (await app.ElementAsync(entry, Ct)).Invoke();

    /// <summary>Sizes the window to <paramref name="size"/> effective pixels at the window's own scale.</summary>
    /// <remarks>
    /// Per-monitor aware for the call: this process is not, so Windows would otherwise read the size in its own scale and grow it by the
    /// ratio between that and the display's (the first captures of 2026-12-11 came out a quarter larger than asked).
    /// </remarks>
    internal static unsafe void Resize(DesktopApp app, (string Name, int Width, int Height) size)
    {
        HWND window = app.Window.CurrentNativeWindowHandle;
        Windows.Win32.UI.HiDpi.DPI_AWARENESS_CONTEXT previous = UiNative.SetThreadDpiAwarenessContext(new Windows.Win32.UI.HiDpi.DPI_AWARENESS_CONTEXT((void*)-4));
        try
        {
            double dpi = UiNative.GetDpiForWindow(window) is var value and > 0 ? value / 96.0 : 1.0;
            // Simulated large screens extend past the edge of a small test monitor.
            Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, (int)Math.Round(size.Width * dpi), (int)Math.Round(size.Height * dpi),
                SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));
        }
        finally
        {
            UiNative.SetThreadDpiAwarenessContext(previous);
        }
    }

    /// <summary>Scrolls Settings' column to <paramref name="percent"/>; false when it does not scroll.</summary>
    internal static async Task<bool> ScrollAsync(DesktopApp app, double percent)
    {
        if (Element.Find(app.Uia, app.Window, "settings.scroll") is not { } found)
        {
            return false;
        }

        var scroll = (IUIAutomationScrollPattern)found.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        if (scroll.CurrentVerticallyScrollable == 0)
        {
            return false;
        }

        scroll.SetScrollPercent(-1, percent);
        try
        {
            _ = await app.Uia.UntilAsync(() => Math.Abs(scroll.CurrentVerticalScrollPercent - percent) < 1 ? app.Window : null, TimeSpan.FromSeconds(5), "scrolled", Ct);
        }
        catch (TimeoutException)
        {
            // A page that grew while it scrolled stands a little short of the place asked for; the picture is taken where it is.
        }

        return true;
    }

    /// <summary>Keeps the window's picture and the bounds of every named element in it, relative to the window's client origin.</summary>
    internal static void Keep(DesktopApp app, string page, string theme, string size, int scale)
    {
        // Require an unchanged window for longer than the transition, within a single caret blink.
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(250));
        string directory = Path.Combine(Root, page);
        Directory.CreateDirectory(directory);
        string name = string.Create(CultureInfo.InvariantCulture, $"{Stage}-{(string.Equals(theme, nameof(ThemeChoice.Graphite), StringComparison.Ordinal) ? "dark" : "light")}-{size}-{scale}");
        capture.Save(Path.Combine(directory, name + ".png"));
        // In the window's own effective pixels: read per-monitor aware, so UI Automation gives physical pixels, then divided by its scale.
        HWND handle = app.Window.CurrentNativeWindowHandle;
        var lines = new StringBuilder();
        unsafe
        {
            Windows.Win32.UI.HiDpi.DPI_AWARENESS_CONTEXT previous = UiNative.SetThreadDpiAwarenessContext(new Windows.Win32.UI.HiDpi.DPI_AWARENESS_CONTEXT((void*)-4));
            try
            {
                double dpi = UiNative.GetDpiForWindow(handle) is var value and > 0 ? value / 96.0 : 1.0;
                lines.Append(CultureInfo.InvariantCulture, $"window {capture.Width}x{capture.Height} scale {dpi:0.###}\n");
                RECT window = app.Window.CurrentBoundingRectangle;
                foreach (Element element in Element.Visible(app.Uia, app.Window).Where(static element => element.IsApps))
                {
                    RECT bounds;
                    try
                    {
                        bounds = element.Native.CurrentBoundingRectangle;
                    }
                    catch (System.Runtime.InteropServices.COMException)
                    {
                        continue;
                    }

                    string label = element.Name.Length > 48 ? element.Name[..48] + "…" : element.Name;
                    lines.Append(CultureInfo.InvariantCulture, $"{(bounds.left - window.left) / dpi:0.#},{(bounds.top - window.top) / dpi:0.#},{(bounds.right - bounds.left) / dpi:0.#},{(bounds.bottom - bounds.top) / dpi:0.#}\t{element.ControlType}\t{element.AutomationId}\t{label.ReplaceLineEndings(" ")}\n");
                }
            }
            finally
            {
                UiNative.SetThreadDpiAwarenessContext(previous);
            }
        }

        File.WriteAllText(Path.Combine(directory, name + ".bounds.txt"), lines.ToString());
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
