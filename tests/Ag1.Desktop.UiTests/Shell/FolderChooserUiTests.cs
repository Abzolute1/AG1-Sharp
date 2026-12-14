using Ag1.Desktop.UiTests.Support;

namespace Ag1.Desktop.UiTests.Shell;

/// <summary>
/// The composer's folder chooser in an unseen window against a real Host (plan revision 150), driven only through UI Automation's
/// patterns: in a chat with no turn, the folder line opens the chooser, the search narrows it, the folder picked opens a blank session
/// there, and the words typed stay in the composer. Both folders are granted by the test's own Host in its own data folder.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class FolderChooserUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Picking_another_folder_in_the_chooser_opens_a_blank_session_there_and_keeps_the_words()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionInAsync("first-folder", transcript: null);
        await host.GrantAsync("game-folder");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        (await app.ElementAsync("composer.input", Ct)).SetValue("make a 2d platformer");

        Element line = await app.ElementAsync("composer.folder", Ct);
        Assert.StartsWith("This chat works in first-folder", line.Name, StringComparison.Ordinal);
        line.Invoke();
        (await app.ElementAsync("composer.folder.search", Ct)).SetValue("game");
        IReadOnlyList<Element> shown = await app.UntilAsync(
            static visible => visible.Any(static element => element.AutomationId.StartsWith("composer.folder.choice.", StringComparison.Ordinal) && element.Name.StartsWith("game-folder", StringComparison.Ordinal)),
            "the game folder in the chooser",
            Ct);
        // Only the chooser's own rows: the folder is named elsewhere in the window too (the folder line, the session panel).
        Assert.DoesNotContain(shown, static element => element.AutomationId.StartsWith("composer.folder.choice.", StringComparison.Ordinal) && element.Name.StartsWith("first-folder", StringComparison.Ordinal));
        shown.First(static element => element.AutomationId.StartsWith("composer.folder.choice.", StringComparison.Ordinal) && element.Name.StartsWith("game-folder", StringComparison.Ordinal)).Invoke();

        await app.Uia.UntilAsync(
            () => Element.Find(app.Uia, app.Window, "composer.folder") is { } moved && moved.Name.StartsWith("This chat works in game-folder", StringComparison.Ordinal) ? moved : null,
            TimeSpan.FromSeconds(30),
            "the chat in the game folder",
            Ct);
        Assert.Equal("make a 2d platformer", (await app.ElementAsync("composer.input", Ct)).ValueText);
    }
}
