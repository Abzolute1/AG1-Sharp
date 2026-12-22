using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The session panel's Outputs on screen (row D-P8-118), in an unseen window driven only through UI Automation: a session that wrote seven
/// files, two of one name, and answered with a drawing shows the newest six rows under Context with Show more, which opens the rest in
/// place. The captures are kept in <c>artifacts/polish</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class OutputsPanelTests
{
    private const string Drawing = "Done. The logo:\n\n```svg\n<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"40\"><title>Logo</title><circle cx=\"20\" cy=\"20\" r=\"16\" fill=\"#78a9f0\"/></svg>\n```";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_outputs_show_under_Context_six_at_first_and_Show_more_opens_the_rest()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await host.ApproveEverythingAsync();
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            ModelScript.Call(
                ("c1", "write", Write("site/index.html", "<title>Site</title>")),
                ("c2", "write", Write("docs/index.html", "<title>Docs</title>")),
                ("c3", "write", Write("src/app.ts", "export const x = 1;")),
                ("c4", "write", Write("README.md", "# Notes")),
                ("c5", "write", Write("styles.css", "body{}")),
                ("c6", "write", Write("data.json", "{}")),
                ("c7", "write", Write("logo.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"))),
            ModelScript.Say(Drawing)));
        await host.PromptAsync(session, "Make the site and draw a logo.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("Done.", StringComparison.Ordinal)), "the conversation", Ct);
        if (!Element.Visible(app.Uia, app.Window).Any(static element => string.Equals(element.AutomationId, "details.pane", StringComparison.Ordinal)))
        {
            (await app.ElementAsync("details.toggle", Ct)).Invoke();
        }

        PolishCapture.Resize(app, ("outputs", 1280, 1040));
        await RevealMoreAsync(app, "Show more");
        await app.UntilAsync(static visible => visible.Count(static element => string.Equals(element.AutomationId, "details.outputs.row", StringComparison.Ordinal)) == 6, "six output rows", Ct);
        Keep(app, "outputs-panel");
        string rows = string.Join(" | ", Element.Visible(app.Uia, app.Window).Where(static element => string.Equals(element.AutomationId, "details.outputs.row", StringComparison.Ordinal)).Select(static element => element.Name));
        Assert.Equal("Drawing Logo | File logo.svg | File data.json | File styles.css | File README.md | File app.ts", rows);

        (await app.ElementAsync("details.outputs.more", Ct)).Invoke();
        await RevealMoreAsync(app, "Show less");
        await app.UntilAsync(static visible => visible.Count(static element => string.Equals(element.AutomationId, "details.outputs.row", StringComparison.Ordinal)) == 8, "all eight output rows", Ct);
        Keep(app, "outputs-panel-more");
        Assert.Contains(Element.Visible(app.Uia, app.Window), static element => string.Equals(element.Name, "File index.html, in docs", StringComparison.Ordinal));
    }

    private static Task<Element> RevealMoreAsync(DesktopApp app, string label) =>
        SettingsScroll.WithinAsync(app, "details.views",
            item => item.AutomationId is "details.outputs.more" && string.Equals(item.Name, label, StringComparison.Ordinal),
            label, Ct, whole: true);

    [Theory]
    [InlineData(1600)]
    [InlineData(960)]
    public async Task File_actions_and_the_read_only_preview_are_reachable_from_an_output(int width)
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await host.ApproveEverythingAsync();
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            ModelScript.Call(("c1", "write", Write("src/review.txt", "One line of text to review."))),
            ModelScript.Say("Done.")));
        await host.PromptAsync(session, "Write the notes.");
        Preview.BoardApp.Window(host.Options.DataDirectory, width, 900);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static item => item.Name.StartsWith("Done.", StringComparison.Ordinal)), "the conversation", Ct);
        if (!Element.Visible(app.Uia, app.Window).Any(static item => string.Equals(item.AutomationId, "details.pane", StringComparison.Ordinal)))
        {
            (await app.ElementAsync("details.toggle", Ct)).Invoke();
        }

        Element file = await app.ElementAsync("details.outputs.row", Ct);
        Assert.Equal("File review.txt", file.Name);
        Assert.Equal(UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId, file.ControlType);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        (await app.ElementAsync("details.outputs.actions", Ct)).Invoke();
        await app.ElementAsync("details.outputs.menu.folder", Ct);
        await app.ElementAsync("details.outputs.menu.path", Ct);
        (await app.ElementAsync("details.outputs.menu.open", Ct)).Invoke();
        Assert.Equal("src/review.txt", (await app.ElementAsync("preview.title", Ct)).Name);
        await app.UntilAsync(static visible => visible.All(static item => !string.Equals(item.AutomationId, "details.pane", StringComparison.Ordinal)), "the details panel to make room", Ct);
        Keep(app, width == 1600 ? "output-preview" : "output-preview-narrow");
        var preview = (await app.ElementAsync("preview.pane", Ct)).Native.CurrentBoundingRectangle;
        var send = (await app.ElementAsync("composer.send", Ct)).Native.CurrentBoundingRectangle;
        var input = (await app.ElementAsync("composer.input", Ct)).Native.CurrentBoundingRectangle;
        bool docked = Element.Visible(app.Uia, app.Window).Any(static item => string.Equals(item.AutomationId, "preview.wide", StringComparison.Ordinal));
        Assert.True(send.right > send.left && preview.right > preview.left);
        if (docked)
        {
            Assert.True(input.left < send.left && send.right <= preview.left);
        }
        else
        {
            Assert.True(preview.left <= input.left && preview.right >= send.right);
        }
        (await app.ElementAsync("preview.close", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.All(static item => !string.Equals(item.AutomationId, "preview.title", StringComparison.Ordinal)), "the preview to close", Ct);
        await app.ElementAsync("details.pane", Ct);

        (await app.ElementAsync("details.outputs.row", Ct)).Invoke();
        Assert.Equal("src/review.txt", (await app.ElementAsync("preview.title", Ct)).Name);
        await app.UntilAsync(static visible => visible.All(static item => !string.Equals(item.AutomationId, "details.pane", StringComparison.Ordinal)), "the panel to yield to the second preview", Ct);
        (await app.ElementAsync("preview.close", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.All(static item => !string.Equals(item.AutomationId, "preview.title", StringComparison.Ordinal)), "the second preview to close", Ct);
        await app.ElementAsync("details.pane", Ct);
        var review = await app.ElementAsync("details.changes.review", Ct);
        Assert.Equal("Review changed files", review.Name);
        review.Invoke();
        await app.UntilAsync(static visible => visible.Any(static item => string.Equals(item.Name, "Hide changed files", StringComparison.Ordinal)), "the review list to open", Ct);
        Keep(app, width == 1600 ? "output-changes" : "output-changes-narrow");
        await app.ElementAsync("details.changes.file", Ct);
        (await app.ElementAsync("details.changes.review", Ct)).Invoke();
        (await app.ElementAsync("details.outputs.actions", Ct)).Invoke();
        (await app.ElementAsync("details.outputs.menu.change", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static item => string.Equals(item.Name, "Added: One line of text to review.", StringComparison.Ordinal)), "the change in the conversation", Ct);
        if (!Element.Visible(app.Uia, app.Window).Any(static item => string.Equals(item.AutomationId, "details.pane", StringComparison.Ordinal)))
        {
            (await app.ElementAsync("details.toggle", Ct)).Invoke();
        }

        (await app.ElementAsync("details.folder", Ct)).Invoke();
        await app.ElementAsync("details.folder.open", Ct);
        await app.ElementAsync("details.folder.copy", Ct);
    }

    private static string Write(string path, string content) =>
        "{\"path\":\"" + System.Text.Json.JsonEncodedText.Encode(path) + "\",\"content\":\"" + System.Text.Json.JsonEncodedText.Encode(content) + "\",\"expectedSha256\":\"absent\"}";

    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "polish");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
    }
}
