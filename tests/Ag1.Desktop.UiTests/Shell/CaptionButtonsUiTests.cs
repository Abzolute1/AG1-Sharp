using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.UiTests.Shell;

/// <summary>
/// The app's own caption buttons (v11's 40 px top bar): each is a button with a name, and maximise asks Windows for the
/// window's own command, after which the button says Restore and puts the window back. Through UI Automation only; the window
/// is the tests' unseen one, so a maximised window covers nothing anyone sees.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class CaptionButtonsUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_caption_buttons_are_named_and_maximise_and_restore_the_window()
    {
        string data = TestManifest.CreateFolder("ag1s-desk-caption-");
        try
        {
            await using DesktopApp app = await DesktopApp.LaunchAsync(data, Ct);
            Assert.Equal("Minimize", (await app.ElementAsync("shell.minimize", Ct)).Name);
            Assert.Equal("Close", (await app.ElementAsync("shell.close", Ct)).Name);
            Element maximise = await app.ElementAsync("shell.maximize", Ct);
            Assert.Equal("Maximize", maximise.Name);

            maximise.Invoke();
            Element restore = await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "shell.maximize") is { Name: "Restore" } found ? found : null, TimeSpan.FromSeconds(30), "the window maximised", Ct);
            restore.Invoke();
            await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "shell.maximize") is { Name: "Maximize" } found ? found : null, TimeSpan.FromSeconds(30), "the window restored", Ct);
        }
        finally
        {
            TestManifest.DeleteFolder(data);
        }
    }
}
