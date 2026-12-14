using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// The way back to a closed preview (row D-P8-117; the owner, 2026-12-05: "I pressed 'X' to hide it and no i don't see anywhere at all
/// where i can find the preview window again?"), in an unseen window against a real Host, with no model. The owner opens a chat's board,
/// closes the pane with its X, and the top bar's "Preview" stays; another chat that never showed a page has none; back in the first chat,
/// "Preview" shows the same board again, and pressed again hides it. Every press is UI Automation's Invoke: no pointer moves. The top bar
/// with "Preview" is kept in <c>artifacts/polish</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class PreviewAgainUiTests
{
    private const string Toggle = "preview.toggle";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_closed_preview_comes_back_from_the_top_bar_in_its_own_chat_only()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string boarded = await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Say("Done.")));
        string plain = await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Say("Done.")));
        string mockups = Directory.CreateDirectory(Path.Combine(host.WorkspaceOf(boarded), "mockups")).FullName;
        await File.WriteAllTextAsync(Path.Combine(mockups, "home.html"), "<!DOCTYPE html><html><head><title>Home</title></head><body><h1>Home</h1></body></html>", Ct);
        BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        var hand = new BoardHand(host.Options.DataDirectory);
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);

        // A chat with nothing shown yet offers no "Preview".
        (await app.ElementAsync("sidebar.session." + boarded, Ct)).Select();
        Element board = await app.ElementAsync("preview.board.open", Ct);
        Assert.Null(Element.Find(app.Uia, app.Window, Toggle));
        board.Invoke();
        await ShownAsync(hand);
        Assert.Equal("Hide the preview", (await app.ElementAsync(Toggle, Ct)).Name);

        // X only hides: "Preview" stays, to show it again.
        (await app.ElementAsync("preview.close", Ct)).Invoke();
        _ = await app.UntilAsync(static shown => !shown.Any(static element => string.Equals(element.AutomationId, "preview.pane", StringComparison.Ordinal)) && shown.Any(static element => string.Equals(element.AutomationId, Toggle, StringComparison.Ordinal) && string.Equals(element.Name, "Show the preview", StringComparison.Ordinal)), "the closed pane and its way back", Ct);
        Keep(app, "preview-button");

        // Another chat has its own: none, as it showed nothing.
        (await app.ElementAsync("sidebar.session." + plain, Ct)).Select();
        _ = await app.UntilAsync(static shown => !shown.Any(static element => string.Equals(element.AutomationId, Toggle, StringComparison.Ordinal)), "no Preview in the other chat", Ct);

        // Back in the first chat: "Preview" brings the same board back, and hides it again.
        (await app.ElementAsync("sidebar.session." + boarded, Ct)).Select();
        (await app.ElementAsync(Toggle, Ct)).Invoke();
        await ShownAsync(hand);
        _ = await app.ElementAsync("preview.pane", Ct);
        _ = await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.AutomationId, Toggle, StringComparison.Ordinal) && string.Equals(element.Name, "Hide the preview", StringComparison.Ordinal)), "Preview that hides", Ct);
        (await app.ElementAsync(Toggle, Ct)).Invoke();
        _ = await app.UntilAsync(static shown => !shown.Any(static element => string.Equals(element.AutomationId, "preview.pane", StringComparison.Ordinal)), "the pane hidden again", Ct);
    }

    private static async Task ShownAsync(BoardHand hand)
    {
        await hand.UntilAsync("location.pathname === '/.ag1s/board/mockups/' && document.querySelectorAll('.frame iframe.shown').length === 1", "the board");
        await hand.RestAsync();
    }

    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "polish");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
