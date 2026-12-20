using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Preview;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Pictures of the preview's strip of tabs for the owner's review (2026-12-13), in an unseen window against a real Host whose scripted model opens pages and shows a
/// mockup: one page alone (no strip, the plain title), the board and three pages, eight pages with the "more" list open, and the pane at
/// its narrowest; in the dark and the light theme, at 100% and 150%. On the way it checks what a picture cannot: the tabs' automation ids,
/// that a click on a tab shows its page, and that the header's buttons stay reachable at the narrowest width. Written to the folder
/// <c>AG1_PREVIEW_TABS_OUT</c> names, and skipped without it. Nothing moves the pointer: every press is UI Automation's Invoke.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class PreviewTabsReviewTests
{
    private const string OutVariable = "AG1_PREVIEW_TABS_OUT";

    private static readonly (string File, string Title)[] Pages =
    [
        ("site/index.html", "Northwind — Home"), ("about.html", "About Northwind"), ("pricing.html", "Pricing and plans"),
        ("blog.html", "Notes from the studio"), ("contact.html", "Contact us"), ("careers.html", "Careers at Northwind"),
        ("faq.html", "Frequently asked questions"), ("press.html", "Press kit"),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, int> Cases => new()
    {
        { nameof(ThemeChoice.Graphite), 100 }, { nameof(ThemeChoice.Graphite), 150 }, { nameof(ThemeChoice.Light), 100 }, { nameof(ThemeChoice.Light), 150 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_preview_tabs_drawn_for_the_owners_review(string theme, int scale)
    {
        string? output = Environment.GetEnvironmentVariable(OutVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(output), $"Set {OutVariable} to the folder the pictures go to.");
        string tone = string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";
        string name(string state) => $"preview-tabs-{state}-{tone}-{scale}.png";

        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        BoardApp.Window(host.Options.DataDirectory, 2120, 1000);
        await File.AppendAllTextAsync(DisplayPreferences.FileIn(host.Options.DataDirectory), $"theme={theme}\nui.scale={scale}\n", Ct);
        TestClient owner = await host.OwnerClientAsync();
        _ = await owner.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", "sk-ant-evidence-0000000000"u8.ToArray()));
        // Leave the same logical room for four tabs at both scales. The final
        // small window below checks overflow and the close button separately.
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct,
            window => PolishCapture.Resize(window, ("tabs", 2120 * scale / 100, 1000 * scale / 100)));
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            Open("c1", Pages[0].File), ModelScript.Say("The home page is open."),
            Open("c2", Pages[1].File), Open("c3", Pages[2].File),
            MockupReviewTests.Call("c4", "mockup", MockupReviewTests.Json(("name", "pricing"), ("html", MockupReviewTests.Pricing), ("title", "Pro plan card"))),
            ModelScript.Say("Two more pages and a pricing card."),
            Open("c5", Pages[3].File), Open("c6", Pages[4].File), Open("c7", Pages[5].File), Open("c8", Pages[6].File), Open("c9", Pages[7].File),
            ModelScript.Say("Every page of the site is open once.")));
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("claude-sonnet-5-5", SessionId.Parse(session), "high"));
        string folder = host.WorkspaceOf(session);
        foreach ((string file, string title) in Pages)
        {
            string path = Path.Combine(folder, file.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, $"<!DOCTYPE html><html><head><title>{title}</title><style>body{{font:16px/1.5 Georgia,serif;margin:48px;color:#2b2118;background:#f6efe4}}</style></head><body><h1>{title}</h1><p>Spaces that work as hard as you do.</p></body></html>", Ct);
        }

        await host.ApproveEverythingAsync();
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        // 1. One page alone: the header keeps its plain title, no strip.
        await host.PromptAsync(session, "Open the home page.");
        await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.AutomationId, "preview.title", StringComparison.Ordinal) && string.Equals(element.Name, "Northwind — Home", StringComparison.Ordinal)), "the home page's title", Ct);
        Assert.Null(Element.Find(app.Uia, app.Window, "preview.tabs"));
        Keep(app, output!, name("single-page"));

        // 2. Two more pages and a mockup: the board, then the three pages, the board shown.
        await host.PromptAsync(session, "Add the about and pricing pages, and a pricing card.");
        await app.UntilAsync(static shown => Has(shown, "preview.tab.mockups") && Has(shown, "preview.tab.site/index.html") && Has(shown, "preview.tab.about.html") && Has(shown, "preview.tab.pricing.html"), "the board and three tabs", Ct);
        await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.AutomationId, "preview.tab.mockups", StringComparison.Ordinal) && element.Name.EndsWith(", shown", StringComparison.Ordinal)), "the board marked", Ct);
        Keep(app, output!, name("board-and-three-pages"));

        // A click on a page's tab shows that page, marked; the board's tab brings the board back.
        (await app.ElementAsync("preview.tab.about.html", Ct)).Invoke();
        await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.AutomationId, "preview.tab.about.html", StringComparison.Ordinal) && element.Name.EndsWith(", shown", StringComparison.Ordinal)), "about.html shown", Ct);
        Keep(app, output!, name("page-chosen"));

        // 3. Eight pages: what does not fit waits behind "more", whose list opens below it.
        PolishCapture.Resize(app, ("overflow", 1400 * scale / 100, 920 * scale / 100));
        await host.PromptAsync(session, "Open every page once.");
        await app.UntilAsync(static shown => Has(shown, "preview.tabs.more") && shown.Any(static element => string.Equals(element.AutomationId, "preview.tab.press.html", StringComparison.Ordinal) && element.Name.EndsWith(", shown", StringComparison.Ordinal)), "the more button", Ct);
        Keep(app, output!, name("many-tabs"));
        (await app.ElementAsync("preview.tabs.more", Ct)).Invoke();
        await app.UntilAsync(static shown => shown.Any(static element => element.AutomationId.StartsWith("preview.tabs.more.", StringComparison.Ordinal)), "the more list", Ct);
        Keep(app, output!, name("more-list-open"));

        // The strip keeps the first tabs that fit and the current page. The last unselected
        // tab must be in the list. Selecting it brings that tab into view and closes the menu.
        (await app.ElementAsync("preview.tabs.more.faq.html", Ct)).Invoke();
        await app.UntilAsync(static shown => !shown.Any(static element => element.AutomationId.StartsWith("preview.tabs.more.", StringComparison.Ordinal)) && shown.Any(static element => string.Equals(element.AutomationId, "preview.tab.faq.html", StringComparison.Ordinal) && element.Name.EndsWith(", shown", StringComparison.Ordinal)), "the FAQ page chosen from the list", Ct);

        await VerifyHeaderAsync(app, scale, output!, name("narrowest"));
    }

    private static async Task VerifyHeaderAsync(DesktopApp app, int scale, string folder, string file)
    {
        // With room for two columns the width toggle must be available. In a narrow window the
        // preview takes all available space and hides just that toggle. No saved choice should change.
        await app.ElementAsync("preview.wide", Ct);
        HWND window = app.Window.CurrentNativeWindowHandle;
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, scale == 150 ? 1100 : 860, 900, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));
        await app.UntilAsync(_ => app.Window.CurrentBoundingRectangle.right - app.Window.CurrentBoundingRectangle.left <= (scale == 150 ? 1110 : 870), "the narrow window", Ct);
        IReadOnlyList<Element> narrow = await app.UntilAsync(static shown => Has(shown, "preview.tabs.more") && Has(shown, "preview.close") && Has(shown, "preview.reload") && !Has(shown, "preview.wide") && Has(shown, "preview.tab.faq.html"), "the narrow header", Ct);
        Element pane = narrow.First(static element => string.Equals(element.AutomationId, "preview.pane", StringComparison.Ordinal));
        Element close = narrow.First(static element => string.Equals(element.AutomationId, "preview.close", StringComparison.Ordinal));
        Windows.Win32.Foundation.RECT inner = pane.Native.CurrentBoundingRectangle, button = close.Native.CurrentBoundingRectangle;
        Assert.True(button.right <= inner.right && button.left >= inner.left, "The close button left the pane at its narrowest.");
        Keep(app, folder, file);
        PolishCapture.Resize(app, ("restored", 1400 * scale / 100, 920 * scale / 100));
        await app.UntilAsync(static shown => Has(shown, "preview.wide") && Has(shown, "preview.reload")
            && Has(shown, "preview.close") && Has(shown, "preview.tab.faq.html"), "the restored header", Ct);
    }

    private static IReadOnlyList<Contracts.Model.ModelEvent> Open(string id, string file) =>
        MockupReviewTests.Call(id, "preview", MockupReviewTests.Json(("action", "open"), ("target", file)));

    private static bool Has(IReadOnlyList<Element> shown, string id) => shown.Any(element => string.Equals(element.AutomationId, id, StringComparison.Ordinal));

    private static void Keep(DesktopApp app, string folder, string file)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(500));
        Directory.CreateDirectory(folder);
        capture.Save(Path.Combine(folder, file));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
