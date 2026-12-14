using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// Keeping a mockup (the owner's request of 2026-12-10): Save on a frame's label asks the app to keep the version it shows, naming it
/// exactly; the page kept is that version as the board's server gives it; the picture is its frame at its own size, always a PNG, the
/// board put back after; and with no board of mockups shown, or that mockup not loaded, nothing is kept.
/// </summary>
public sealed class MockupKeepTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000d");
    private const string Origin = "http://127.0.0.1:50123";
    private const string Png = "iVBORw0KGgo=";
    private static readonly string Folder = BoardLayouts.MockupsFolderOf(Session);
    private static readonly string Board = Origin + "/" + Folder + "/";

    private const string State = """
        {"type":"state","view":{"x":0,"y":0,"zoom":0.5},"selected":null,"frames":[
          {"file":"home.html","x":0,"y":0,"width":960,"height":412,"sized":false,"title":"Home","loaded":true,"version":1,"versions":2}]}
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(PreviewDesk Desk, FakeBrowser Browser)> ShownAsync()
    {
        var desk = new PreviewDesk(new InlineUi());
        var browser = new FakeBrowser
        {
            Evaluate = static expression => expression switch
            {
                PreviewShots.PixelRatio => """{"result":{"type":"number","value":2}}""",
                PreviewShots.Unpose => """{"result":{"type":"boolean","value":true}}""",
                _ when expression.StartsWith("window.ag1sPicture ? window.ag1sPicture.pose(\"home.html\"", StringComparison.Ordinal) =>
                    """{"result":{"type":"object","value":{"x":1208,"y":0,"width":960,"height":412,"room":{"width":2200,"height":800}}}}""",
                _ when expression.StartsWith("fetch('home.html?v=1'", StringComparison.Ordinal) =>
                    """{"result":{"type":"string","value":"<!DOCTYPE html><html><body>Home v1</body></html>"}}""",
                _ => """{"result":{"type":"object","subtype":"null","value":null}}""",
            },
            DevToolsAnswer = static (method, _) => string.Equals(method, PreviewShots.Capture, StringComparison.Ordinal) ? """{"data":"PNG"}""".Replace("PNG", Png, StringComparison.Ordinal) : "{}",
        };
        desk.Show(browser);
        browser.Loading = address =>
        {
            if (string.Equals(address.AbsoluteUri, Board, StringComparison.Ordinal))
            {
                desk.Said("{\"type\":\"ready\",\"folder\":\"" + Folder + "\"}");
                desk.Said(State);
            }
        };
        _ = await desk.RunAsync(new PreviewRequestBody("m1", Session, PreviewActions.Mockup, Board, Origin, Name: PreviewActions.MockupsTarget, TimeoutMs: 20_000, Key: "k3y", Board: Folder, Frame: "home.html", Version: 1), Ct);
        browser.DevTools.Clear();
        browser.Scripts.Clear();
        return (desk, browser);
    }

    [Fact]
    public async Task Save_names_the_version_shown_and_the_page_and_picture_kept_are_that_versions()
    {
        (PreviewDesk desk, FakeBrowser browser) = await ShownAsync();
        var said = new List<MockupSaidEventArgs>();
        desk.Mockup.Said += (_, one) => said.Add(one);

        // Save asks the app to keep the version the frame shows; a Save in any other shape asks nothing.
        desk.Said("""{"type":"keep","file":"home.html","version":1}""");
        desk.Said("""{"type":"keep","file":"home.html","version":1,"path":"C:/x"}""");
        desk.Said("""{"type":"keep","file":"../home.html","version":1}""");
        MockupSaidEventArgs keep = Assert.Single(said);
        Assert.Equal((Session.ToString(), MockupSaidKind.Keep, new MockupReference("home", 1, "Home")), (keep.SessionId, keep.Kind, keep.Reference));

        // The page is that version as the board's server gives it.
        Assert.Equal("<!DOCTYPE html><html><body>Home v1</body></html>", await desk.Mockup.PageAsync("home", 1, Ct));
        Assert.Null(await desk.Mockup.PageAsync("card", 1, Ct));
        Assert.Null(await desk.Mockup.PageAsync("../home", 1, Ct));

        // The picture is the frame at its own size, a PNG, captured beyond the view under a still picture, the board put back.
        Assert.Equal(Convert.FromBase64String(Png), await desk.Mockup.PictureAsync("home", Ct));
        Assert.Equal([PreviewShots.Capture, PreviewShots.Grow, PreviewShots.Capture, PreviewShots.Shrink], browser.DevTools.Select(static call => call.Method), StringComparer.Ordinal);
        Assert.DoesNotContain("jpeg", browser.DevTools[2].Parameters, StringComparison.Ordinal);
        Assert.Equal(PreviewShots.Unpose, browser.Scripts[^1]);

        // A mockup the board does not show loaded gives no picture.
        Assert.Null(await desk.Mockup.PictureAsync("card", Ct));
    }

    [Fact]
    public async Task With_no_board_of_mockups_shown_nothing_is_kept_and_the_owner_is_told_only_where_the_pane_can_say_it()
    {
        var desk = new PreviewDesk(new InlineUi());
        desk.Show(new FakeBrowser());

        Assert.Null(await desk.Mockup.PageAsync("home", 1, Ct));
        Assert.Null(await desk.Mockup.PictureAsync("home", Ct));
        Assert.False(desk.Mockup.TellOwner(MockupWords.NotSaved("home", 1)));
        Assert.Null(desk.Page.Notice);
    }

    [Fact]
    public async Task A_save_that_kept_nothing_is_said_under_the_panes_header_for_a_while()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var desk = new PreviewDesk(new InlineUi(), time);
        var browser = new FakeBrowser();
        desk.Show(browser);
        browser.Loading = _ =>
        {
            desk.Said("{\"type\":\"ready\",\"folder\":\"" + Folder + "\"}");
            desk.Said(State);
        };
        _ = await desk.RunAsync(new PreviewRequestBody("m1", Session, PreviewActions.Mockup, Board, Origin, Name: PreviewActions.MockupsTarget, TimeoutMs: 20_000, Key: "k3y", Board: Folder, Frame: "home.html", Version: 1), Ct);

        string words = MockupWords.NotSaved("home", 1);
        Assert.True(desk.Mockup.TellOwner(words));
        Assert.Equal("Mockup home version 1 was not saved: it is not shown on the board now. Show it, then save again.", desk.Page.Notice);

        time.Advance(MockupDesk.ToldFor - TimeSpan.FromSeconds(1));
        Assert.Equal(words, desk.Page.Notice);
        // The pane's timer posts the clearing to the UI, which runs it inline here: it is done when the advance returns.
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(desk.Page.Notice);
    }
}
