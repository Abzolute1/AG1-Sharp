using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// The way back to a closed preview (row D-P8-117; the owner, 2026-12-05: "I pressed 'X' to hide it and no i don't see anywhere at all
/// where i can find the preview window again?"), over a fake browser: "Preview" is offered for the chat on screen once its pane showed a
/// page, and only for that chat; it says whether it hides or shows; it brings the same page back at the same address, and the model's reads
/// work on it again; Ctrl+Shift+P in the page asks the same; and the window's keys have it.
/// </summary>
public sealed class PreviewAgainTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private static readonly SessionId Other = SessionId.Parse("ses_0000000000000000000000000000000b");
    private const string Origin = "http://127.0.0.1:50123";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Preview_is_offered_per_chat_and_brings_the_same_page_back()
    {
        var desk = new PreviewDesk(new InlineUi());
        var browser = new FakeBrowser();
        desk.Show(browser);
        desk.Select(Session.ToString());
        Assert.Equal((false, false), (desk.HasPreview, desk.PreviewShown));

        // The model opens a page: "Preview" hides it.
        Assert.Null((await desk.RunAsync(new PreviewRequestBody("r1", Session, PreviewActions.Open, Origin + "/game/index.html", Origin, Name: "game/index.html", TimeoutMs: 20_000, Key: "k3y"), Ct)).Refusal);
        Assert.Equal((true, true), (desk.HasPreview, desk.PreviewShown));

        // X only hides: "Preview" stays, to show it again; the model is told the owner closed it.
        desk.Closed();
        Assert.Equal((true, false, true), (desk.HasPreview, desk.PreviewShown, desk.Page.ClosedByUser));
        Assert.Equal(PreviewWords.Closed, (await desk.RunAsync(new PreviewRequestBody("r2", Session, PreviewActions.Text, TimeoutMs: 10_000), Ct)).Refusal);

        // Another chat that never showed a page has none; back in the first, it is there again.
        desk.Select(Other.ToString());
        Assert.Equal((false, false), (desk.HasPreview, desk.PreviewShown));
        Assert.Null(await desk.ShowAgainAsync(Ct));
        Assert.Single(browser.Loaded);
        desk.Select(Session.ToString());
        Assert.True(desk.HasPreview);

        // Shown again: the same page at the same address, open for the model's reads.
        Assert.Null(await desk.ShowAgainAsync(Ct));
        Assert.Equal([new Uri(Origin + "/game/index.html"), new Uri(Origin + "/game/index.html")], browser.Loaded);
        Assert.Equal((true, true, "game/index.html", "k3y", Session.ToString()), (desk.HasPreview, desk.PreviewShown, desk.Page.Name, desk.Page.Key, desk.Page.SessionId));
        Assert.Null((await desk.RunAsync(new PreviewRequestBody("r3", Session, PreviewActions.Text, TimeoutMs: 10_000), Ct)).Refusal);

        // The pane showing the first chat's page: in the other chat, "Preview" is not shown, as it has none.
        desk.Select(Other.ToString());
        Assert.Equal((false, false), (desk.HasPreview, desk.PreviewShown));
    }

    [Fact]
    public void Ctrl_Shift_P_in_the_page_asks_for_the_same_and_the_window_has_the_key()
    {
        var desk = new PreviewDesk(new InlineUi());
        int asked = 0;
        desk.ToggleAsked += (_, _) => asked++;
        string key = PreviewKeys.NewKey();

        desk.KeyPressed(PreviewKeys.Of("{\"type\":\"debug\",\"args\":[{\"type\":\"string\",\"value\":\"ag1s-key " + key + " preview\"}]}", key)!);

        Assert.Equal(1, asked);
        Assert.Contains("e.code === 'KeyP'", PreviewKeys.Script(key), StringComparison.Ordinal);
        Shortcut shortcut = Shortcuts.Of(Shortcuts.Preview);
        Assert.Equal(("Show or hide the preview", "Ctrl+Shift+P"), (shortcut.Description, shortcut.Gesture));
    }
}
