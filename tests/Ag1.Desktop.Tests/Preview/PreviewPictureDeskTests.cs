using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// The preview's pictures on the desktop's side (plan revision 183, row D-P8-106), over a fake browser: a page's picture is the part in
/// view, or all of it with full, captured at a scale that keeps its long side within 1568 pixels whatever the display's pixel ratio; a
/// frame's picture is the frame at its own size, the same at any zoom of the board, taken while the board draws it beyond the view under a
/// still picture of the view and put back afterwards even when the capture fails; a PNG too large to send is taken again as a JPEG; and a
/// frame not loaded, or a capture that gives nothing, is refused in one sentence.
/// </summary>
public sealed class PreviewPictureDeskTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private const string Origin = "http://127.0.0.1:50123";
    private const string BoardAddress = Origin + "/.ag1s/board/mockups/";
    private const string Png = "iVBORw0KGgo=";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Board(double zoom, bool loaded = true) => """
        {"type":"state","view":{"x":-900,"y":-300,"zoom":ZOOM},"selected":null,"frames":[
          {"file":"home.html","x":0,"y":0,"width":1280,"height":800,"sized":false,"title":"Home","loaded":LOADED},
          {"file":"phone.html","x":1376,"y":0,"width":390,"height":844,"sized":false,"title":"Phone","loaded":true}]}
        """.Replace("ZOOM", zoom.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("LOADED", loaded ? "true" : "false", StringComparison.Ordinal);

    private static (PreviewDesk Desk, FakeBrowser Browser) Desk(double ratio = 1)
    {
        var desk = new PreviewDesk(new InlineUi());
        var browser = new FakeBrowser
        {
            Evaluate = expression => expression switch
            {
                PreviewShots.PixelRatio => """{"result":{"type":"number","value":RATIO}}""".Replace("RATIO", ratio.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal),
                PreviewShots.Unpose => """{"result":{"type":"boolean","value":true}}""",
                _ when expression.StartsWith("window.ag1sPicture ? window.ag1sPicture.pose(\"phone.html\"", StringComparison.Ordinal) =>
                    """{"result":{"type":"object","value":{"x":1208,"y":0,"width":390,"height":844}}}""",
                _ when expression.StartsWith("window.ag1sPicture ? window.ag1sPicture.pose(", StringComparison.Ordinal) =>
                    """{"result":{"type":"object","value":{"x":1208,"y":0,"width":1280,"height":800,"room":{"width":2488,"height":1000}}}}""",
                _ => """{"result":{"type":"undefined"}}""",
            },
            DevToolsAnswer = (method, _) => method switch
            {
                PreviewShots.Metrics => """{"cssVisualViewport":{"pageX":0,"pageY":240,"clientWidth":1200,"clientHeight":700},"cssContentSize":{"width":1200,"height":5200}}""",
                PreviewShots.Capture => """{"data":"PNG"}""".Replace("PNG", Png, StringComparison.Ordinal),
                _ => "{}",
            },
        };
        desk.Show(browser);
        return (desk, browser);
    }

    private static PreviewRequestBody Open(bool board) => board
        ? new("r1", Session, PreviewActions.Open, BoardAddress, Origin, Name: "mockups/", TimeoutMs: 20_000, Key: "k3y", Board: "mockups")
        : new("r1", Session, PreviewActions.Open, Origin + "/index.html", Origin, Name: "index.html", TimeoutMs: 20_000, Key: "k3y");

    private static PreviewRequestBody Picture(string? frame = null, bool full = false) => new("r2", Session, PreviewActions.Picture, TimeoutMs: 15_000, Frame: frame, Full: full);

    private static JsonElement Clip(string parameters)
    {
        using JsonDocument document = JsonDocument.Parse(parameters);
        return document.RootElement.Clone();
    }

    private static async Task<(PreviewDesk Desk, FakeBrowser Browser)> BoardAsync(double zoom, double ratio = 1, bool loaded = true)
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk(ratio);
        browser.Loading = _ => desk.Said(Board(zoom, loaded));
        _ = await desk.RunAsync(Open(board: true), Ct);
        browser.DevTools.Clear();
        browser.Scripts.Clear();
        return (desk, browser);
    }

    [Fact]
    public async Task A_pages_picture_is_the_part_in_view_or_with_full_all_of_it_its_long_side_within_the_limit_at_any_pixel_ratio()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk(ratio: 1.5);
        _ = await desk.RunAsync(Open(board: false), Ct);

        PreviewAnswerBody view = await desk.RunAsync(Picture(), Ct);
        JsonElement viewed = Clip(browser.DevTools.Last(static call => string.Equals(call.Method, PreviewShots.Capture, StringComparison.Ordinal)).Parameters);
        PreviewAnswerBody whole = await desk.RunAsync(Picture(full: true), Ct);
        JsonElement all = Clip(browser.DevTools.Last(static call => string.Equals(call.Method, PreviewShots.Capture, StringComparison.Ordinal)).Parameters);

        Assert.Equal(Png, view.Picture);
        Assert.Null(view.Refusal);
        Assert.Equal("A picture of index.html as shown in the preview, the part in view, 1200x700 CSS pixels.", view.Text);
        Assert.Equal((0, 240, 1200, 700, false), (viewed.GetProperty("clip").GetProperty("x").GetDouble(), viewed.GetProperty("clip").GetProperty("y").GetDouble(), viewed.GetProperty("clip").GetProperty("width").GetDouble(), viewed.GetProperty("clip").GetProperty("height").GetDouble(), viewed.GetProperty("captureBeyondViewport").GetBoolean()));
        Assert.Equal(1 / 1.5, viewed.GetProperty("clip").GetProperty("scale").GetDouble(), 5);
        Assert.Equal("A picture of the whole of index.html, 1200x5200 CSS pixels.", whole.Text);
        Assert.True(all.GetProperty("captureBeyondViewport").GetBoolean());

        // 5,200 CSS pixels tall at a ratio of 1.5: drawn 1,568 pixels tall at most.
        Assert.Equal(1568, Math.Round(5200 * all.GetProperty("clip").GetProperty("scale").GetDouble() * 1.5));
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task A_frames_picture_is_the_frame_at_its_own_size_whatever_the_boards_zoom_under_a_still_picture_and_put_back(double zoom)
    {
        (PreviewDesk desk, FakeBrowser browser) = await BoardAsync(zoom);

        PreviewAnswerBody answer = await desk.RunAsync(Picture("home.html"), Ct);

        Assert.Equal(Png, answer.Picture);
        Assert.Equal("A picture of the frame home.html at its own size, 1280x800 CSS pixels, whatever the board's zoom.", answer.Text);

        // First the still picture of the view, then the frame drawn beyond it in a page made large enough to hold it, captured there at its
        // own size; then the page is given back its size and the frame put back.
        Assert.Equal([PreviewShots.Capture, PreviewShots.Grow, PreviewShots.Capture, PreviewShots.Shrink], browser.DevTools.Select(static call => call.Method), StringComparer.Ordinal);
        Assert.Equal(PreviewShots.View, browser.DevTools[0].Parameters);
        Assert.Equal("""{"width":2488,"height":1000,"deviceScaleFactor":0,"mobile":false}""", browser.DevTools[1].Parameters);
        JsonElement clip = Clip(browser.DevTools[2].Parameters);
        Assert.Equal((1208, 0, 1280, 800, 1d, false), (clip.GetProperty("clip").GetProperty("x").GetDouble(), clip.GetProperty("clip").GetProperty("y").GetDouble(), clip.GetProperty("clip").GetProperty("width").GetDouble(), clip.GetProperty("clip").GetProperty("height").GetDouble(), clip.GetProperty("clip").GetProperty("scale").GetDouble(), clip.GetProperty("captureBeyondViewport").GetBoolean()));
        Assert.Contains(browser.Scripts, static script => script.StartsWith("window.ag1sPicture ? window.ag1sPicture.pose(\"home.html\", \"data:image/png;base64," + Png + "\")", StringComparison.Ordinal));
        Assert.Equal(PreviewShots.Unpose, browser.Scripts[^1]);
    }

    [Fact]
    public async Task A_frame_is_put_back_even_when_its_capture_fails()
    {
        (PreviewDesk desk, FakeBrowser browser) = await BoardAsync(0.5);
        int captures = 0;
        browser.DevToolsAnswer = (method, _) => string.Equals(method, PreviewShots.Capture, StringComparison.Ordinal) && ++captures == 2 ? throw new InvalidOperationException("the capture failed") : """{"data":"PNG"}""".Replace("PNG", Png, StringComparison.Ordinal);

        await Assert.ThrowsAsync<InvalidOperationException>(() => desk.RunAsync(Picture("phone.html"), Ct));

        // The phone's answer names no room: the page is made as large as the posed frame reaches.
        Assert.Equal("""{"width":1598,"height":844,"deviceScaleFactor":0,"mobile":false}""", browser.DevTools.Single(static call => string.Equals(call.Method, PreviewShots.Grow, StringComparison.Ordinal)).Parameters);
        Assert.Equal(PreviewShots.Shrink, browser.DevTools[^1].Method);
        Assert.Equal(PreviewShots.Unpose, browser.Scripts[^1]);
    }

    [Fact]
    public async Task A_png_too_large_to_send_is_taken_again_as_a_jpeg()
    {
        (PreviewDesk desk, FakeBrowser browser) = await BoardAsync(1);
        string large = new('A', PreviewShots.MostPngChars + 4);
        browser.DevToolsAnswer = (method, parameters) => !string.Equals(method, PreviewShots.Capture, StringComparison.Ordinal) ? "{}"
            : parameters.Contains("\"jpeg\"", StringComparison.Ordinal) ? """{"data":"/9j/4AAQ"}""" : "{\"data\":\"" + large + "\"}";

        PreviewAnswerBody answer = await desk.RunAsync(Picture("phone.html"), Ct);

        Assert.Equal("/9j/4AAQ", answer.Picture);
        Assert.Equal(90, Clip(browser.DevTools.Last(static call => string.Equals(call.Method, PreviewShots.Capture, StringComparison.Ordinal)).Parameters).GetProperty("quality").GetInt32());
    }

    [Fact]
    public async Task A_frame_not_loaded_or_not_on_the_board_and_a_capture_that_gives_nothing_are_refused_in_one_sentence()
    {
        (PreviewDesk desk, FakeBrowser browser) = await BoardAsync(1, loaded: false);

        PreviewAnswerBody loading = await desk.RunAsync(Picture("home.html"), Ct);
        PreviewAnswerBody missing = await desk.RunAsync(Picture("menu.html"), Ct);
        browser.DevToolsAnswer = static (_, _) => "{}";
        PreviewAnswerBody nothing = await desk.RunAsync(Picture("phone.html"), Ct);

        Assert.Equal(PreviewWords.FrameNotReady("home.html"), loading.Refusal);
        Assert.Equal(PreviewWords.NoFrame("menu.html", "mockups"), missing.Refusal);
        Assert.Equal(PreviewWords.NoPicture, nothing.Refusal);
        Assert.All([loading, missing, nothing], static answer => Assert.Null(answer.Picture));
    }

    [Fact]
    public async Task A_boards_picture_without_a_frame_is_the_board_as_the_owner_sees_it()
    {
        (PreviewDesk desk, _) = await BoardAsync(0.5);

        PreviewAnswerBody answer = await desk.RunAsync(Picture(), Ct);

        Assert.Equal(Png, answer.Picture);
        Assert.Equal("A picture of the board of mockups/ as the owner sees it, 1200x700 CSS pixels.", answer.Text);
    }
}
