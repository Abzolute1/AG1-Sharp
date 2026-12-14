using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using Ag1.Host.Preview;
using Ag1.Host.Preview.Board;
using Ag1.Host.Preview.Mockups;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Host.Tests.Preview;

/// <summary>
/// The mockup tool's Host side (the owner's request of 2026-12-10): every version kept in the data directory, never in the workspace, within
/// the caps of 30 versions, 100 names and 1 MiB, refused past them in words the model can act on; a fragment wrapped in a styled document
/// with sendPrompt, a full document and an SVG served as given with only sendPrompt added; the size asked for, else the head's, else 720
/// wide and measured; and the session's board on the file server, answered only for a session opened there, with no reach beyond itself.
/// </summary>
public sealed class MockupHostTests : IAsyncDisposable
{
    private static readonly SessionId Session = SessionId.FromValue(0x1234);
    private static readonly SessionId Other = SessionId.FromValue(0x5678);

    private readonly TestWorkspace _workspace = new();
    private readonly string _data;
    private readonly MockupStore _store;
    private readonly WorkspaceFileServer _server;

    public MockupHostTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_workspace.Outside, "data")).FullName;
        _store = new MockupStore(_data);
        WorkspaceHandle? handle = _workspace.Open();
        try
        {
            _server = WorkspaceFileServer.Start(handle, mockups: _store);
            handle = null;
        }
        finally
        {
            handle?.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _workspace.Dispose();
    }

    [Fact]
    public void Every_version_is_kept_in_the_data_directory_and_none_in_the_workspace()
    {
        MockupVersion first = _store.Save(Session, new MockupOrder("home", "<h1>One</h1>"));
        MockupVersion second = _store.Save(Session, new MockupOrder("home", "<h1>Two</h1>", Title: "Home page"));
        _ = _store.Save(Session, new MockupOrder("pricing-b", "<p>B</p>"));

        Assert.Equal((1, 2), (first.Version, second.Version));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_workspace.Root));
        string named = Path.Combine(_data, "sessions", Session.ToString(), "mockups", "m-home");
        Assert.Equal(["1.html", "1.json", "2.html", "2.json"], Directory.EnumerateFiles(named).Select(Path.GetFileName).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(["home", "pricing-b"], _store.List(Session).Select(static mockup => mockup.Name), StringComparer.Ordinal);
        Assert.Equal((2, 2, "Home page"), (_store.List(Session)[0].Version, _store.List(Session)[0].Versions, _store.List(Session)[0].Title));
        Assert.Contains("<h1>One</h1>", _store.Document(Session, "home", 1)!.Value.Document, StringComparison.Ordinal);
        Assert.Contains("<h1>Two</h1>", _store.Document(Session, "home", null)!.Value.Document, StringComparison.Ordinal);
        Assert.Null(_store.Document(Session, "home", 3));
        Assert.Empty(_store.List(Other));
    }

    /// <summary>The order the catalog makes of "Settings — compact" (2026-12-10): kept under its slug, answered with the name to repeat.</summary>
    [Fact]
    public void A_slugged_name_is_kept_under_the_slug_with_the_words_as_its_title_and_answered_with_the_name_to_repeat()
    {
        MockupVersion kept = _store.Save(Session, new MockupOrder("settings-compact", "<h1>Settings</h1>", Title: "Settings — compact"));

        Assert.Equal(("settings-compact", "Settings — compact"), (_store.List(Session)[0].Name, _store.List(Session)[0].Title));
        Assert.StartsWith("Showed mockup settings-compact version 1 \"Settings — compact\"", MockupWords.Shown(kept), StringComparison.Ordinal);
        Assert.StartsWith("Kept mockup settings-compact version 1 \"Settings — compact\"", MockupWords.NoDesktop(kept), StringComparison.Ordinal);
        Assert.StartsWith("Kept mockup settings-compact version 1 \"Settings — compact\"", MockupWords.NotShown(kept, "the pane is closed."), StringComparison.Ordinal);
    }

    [Fact]
    public void A_name_past_thirty_versions_is_refused_with_a_new_name_to_use()
    {
        for (int version = 1; version <= MockupLimits.MostVersions; version++)
        {
            _ = _store.Save(Session, new MockupOrder("home", "<p>" + version.ToString(CultureInfo.InvariantCulture) + "</p>"));
        }

        ToolException refused = Assert.Throws<ToolException>(() => _store.Save(Session, new MockupOrder("home", "<p>31</p>")));

        Assert.Equal(ErrorCodes.PreviewRefused, refused.Code);
        Assert.Contains("already has 30 versions", refused.Message, StringComparison.Ordinal);
        Assert.Contains("home-2", refused.Message, StringComparison.Ordinal);
        Assert.Equal(30, _store.Find(Session, "home", null)!.Version);
    }

    [Fact]
    public void A_hundred_and_first_name_is_refused_but_a_kept_name_still_takes_a_version()
    {
        for (int name = 0; name < MockupLimits.MostNames; name++)
        {
            _ = _store.Save(Session, new MockupOrder("m" + name.ToString(CultureInfo.InvariantCulture), "<p>x</p>"));
        }

        ToolException refused = Assert.Throws<ToolException>(() => _store.Save(Session, new MockupOrder("one-more", "<p>x</p>")));
        MockupVersion revised = _store.Save(Session, new MockupOrder("m7", "<p>y</p>"));

        Assert.Contains("100 mockups", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Revise one of them", refused.Message, StringComparison.Ordinal);
        Assert.Equal(2, revised.Version);
    }

    [Fact]
    public void A_mockup_past_one_mebibyte_a_bad_name_or_a_bad_size_is_refused_and_nothing_is_kept()
    {
        string large = "<p>" + new string('x', MockupLimits.MostBytes) + "</p>";

        Assert.Contains("at most 1 MiB", Assert.Throws<ToolException>(() => _store.Save(Session, new MockupOrder("big", large))).Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, Assert.Throws<ToolException>(() => _store.Save(Session, new MockupOrder("Home", "<p/>"))).Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, Assert.Throws<ToolException>(() => _store.Save(Session, new MockupOrder("con/../x", "<p/>"))).Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, Assert.Throws<ToolException>(() => _store.Save(Session, new MockupOrder("home", "<p/>", Width: 50))).Code);
        Assert.Empty(_store.List(Session));
    }

    [Fact]
    public void A_name_that_is_a_device_name_on_windows_is_kept_like_any_other()
    {
        MockupVersion kept = _store.Save(Session, new MockupOrder("con", "<p>console</p>"));

        Assert.Equal("con", kept.Name);
        Assert.Contains("console", _store.Document(Session, "con", 1)!.Value.Document, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mockup_kept_without_the_desktop_tells_the_model_how_the_user_will_find_it_not_that_it_opens_by_itself()
    {
        MockupVersion kept = _store.Save(Session, new MockupOrder("home", "<p>Home</p>"));

        string words = Ag1.Host.Preview.Mockups.MockupWords.NoDesktop(kept);

        Assert.Contains("nobody sees it yet", words, StringComparison.Ordinal);
        Assert.Contains("which the user opens with Show on its card in the conversation once the app is open", words, StringComparison.Ordinal);
    }

    [Fact]
    public void The_size_asked_for_wins_then_the_heads_then_a_fragment_is_720_wide_and_measured()
    {
        MockupVersion asked = _store.Save(Session, new MockupOrder("a", """<meta name="ag1s-frame" content="width=390,height=844"><p>a</p>""", Width: 500, Height: 300));
        MockupVersion declared = _store.Save(Session, new MockupOrder("b", """<meta name="ag1s-frame" content="width=390,height=844"><p>b</p>"""));
        MockupVersion fragment = _store.Save(Session, new MockupOrder("c", "<p>c</p>"));
        MockupVersion wide = _store.Save(Session, new MockupOrder("d", "<p>d</p>", Width: 1200));
        MockupVersion page = _store.Save(Session, new MockupOrder("e", "<!doctype html><html><head><title>Page</title></head><body>e</body></html>"));
        MockupVersion picture = _store.Save(Session, new MockupOrder("f", """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 640 480"><rect width="640" height="480"/></svg>"""));

        Assert.Equal((500, 300, false), (asked.Width, asked.Height, asked.Measured));
        Assert.Equal((390, 844, false), (declared.Width, declared.Height, declared.Measured));
        Assert.Equal((720, 600, true), (fragment.Width, fragment.Height, fragment.Measured));
        Assert.Equal((1200, 600, true), (wide.Width, wide.Height, wide.Measured));
        Assert.Equal((1280, 800, false, "Page"), (page.Width, page.Height, page.Measured, page.Title));
        Assert.Equal((640, 480, false, MockupKind.Svg), (picture.Width, picture.Height, picture.Measured, picture.Kind));
    }

    [Fact]
    public void A_fragment_is_wrapped_with_the_base_style_and_send_prompt()
    {
        string document = MockupDocument.Of("<h1>Hi</h1>", MockupDocument.KindOf("  <!-- note --> <h1>Hi</h1>"), "A <b>title</b>");

        Assert.StartsWith("<!DOCTYPE html>", document, StringComparison.Ordinal);
        Assert.Contains("<title>A &lt;b&gt;title&lt;/b&gt;</title>", document, StringComparison.Ordinal);
        foreach (string variable in (string[])["--bg", "--surface", "--text", "--muted", "--accent", "--accent-text", "--border", "--radius", "--font", "--mono"])
        {
            Assert.Contains(variable + ":", document, StringComparison.Ordinal);
        }

        Assert.Contains("prefers-color-scheme: dark", document, StringComparison.Ordinal);
        Assert.Contains("sendPrompt", document, StringComparison.Ordinal);
        Assert.Contains("<body>\n<h1>Hi</h1>\n</body>", document, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<!DOCTYPE html><html><head><title>x</title></head><body>x</body></html>", "Document")]
    [InlineData("<html><body>x</body></html>", "Document")]
    [InlineData("<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\"></svg>", "Svg")]
    [InlineData("<svg viewBox=\"0 0 10 10\"></svg>", "Svg")]
    [InlineData("<div><svg></svg></div>", "Fragment")]
    [InlineData("<p>html</p>", "Fragment")]
    public void A_document_or_an_svg_is_served_as_given_with_only_the_script_added(string html, string named)
    {
        MockupKind kind = Enum.Parse<MockupKind>(named);
        Assert.Equal(kind, MockupDocument.KindOf(html));
        string served = MockupDocument.Of(html, kind, "t");

        Assert.Contains("sendPrompt", served, StringComparison.Ordinal);
        if (kind != MockupKind.Fragment)
        {
            Assert.DoesNotContain("--accent-text", served, StringComparison.Ordinal);
            Assert.Equal(html.Length, served.Replace(MockupDocument.Script, string.Empty, StringComparison.Ordinal).Length - Added(kind));
        }
    }

    [Fact]
    public void The_sessions_board_is_answered_only_once_opened_on_this_server()
    {
        _ = _store.Save(Session, new MockupOrder("home", "<h1>Home</h1>"));
        string board = BoardAddress.MockupsOf(Session);

        Assert.Equal(404, _server.Answer(Head(board)).Code);
        Assert.Equal(404, _server.Answer(Head(board + "list")).Code);
        Assert.Equal(404, _server.Answer(Head(board + "home.html?v=1")).Code);

        _server.Sessions!.Open(Session);
        FileReply page = _server.Answer(Head(board));
        FileReply document = _server.Answer(Head(board + "home.html?v=1"));
        FileReply latest = _server.Answer(Head(board + "home.html"));

        Assert.Equal(200, page.Code);
        Assert.Contains("/.ag1s/board.js", Text(page), StringComparison.Ordinal);
        Assert.Equal((200, "text/html; charset=utf-8", SessionBoards.Policy), (document.Code, document.Type, document.Policy));
        Assert.Contains("<h1>Home</h1>", Text(document), StringComparison.Ordinal);
        Assert.Equal(Text(document), Text(latest));
        Assert.Equal(404, _server.Answer(Head(BoardAddress.MockupsOf(Other))).Code);
        Assert.Equal("http://127.0.0.1:" + _server.Port.ToString(CultureInfo.InvariantCulture) + board, _server.MockupsOf(Session));
    }

    [Fact]
    public void The_boards_list_names_each_versions_own_title_so_an_older_version_is_labelled_as_it_was()
    {
        _ = _store.Save(Session, new MockupOrder("home", "<h1>One</h1>", Title: "First idea"));
        _ = _store.Save(Session, new MockupOrder("home", "<h1>Two</h1>"));
        _ = _store.Save(Session, new MockupOrder("home", "<!doctype html><title>Third</title><p>3</p>"));
        _server.Sessions!.Open(Session);

        using JsonDocument list = JsonDocument.Parse(Text(_server.Answer(Head(BoardAddress.MockupsOf(Session) + "list"))));
        JsonElement home = list.RootElement.GetProperty("frames")[0];

        Assert.Equal(("Third", "3", 3), (home.GetProperty("title").GetString(), home.GetProperty("stamp").GetString(), home.GetProperty("versions").GetInt32()));
        Assert.Equal(["First idea", "home", "Third"], home.GetProperty("titles").EnumerateArray().Select(static title => title.GetString()), StringComparer.Ordinal);
        Assert.Equal(["First idea", "home"], _store.Find(Session, "home", 2)!.Titles, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("home.html?v=0")]
    [InlineData("home.html?v=-1")]
    [InlineData("home.html?v=x")]
    [InlineData("home.html?v=2")]
    [InlineData("home.htm")]
    [InlineData("Home.html")]
    [InlineData("m-home/1.html")]
    [InlineData("../../index.html")]
    [InlineData("%2e%2e/%2e%2e/index.html")]
    [InlineData("board.json")]
    [InlineData("?x=1")]
    public void Nothing_but_a_kept_version_is_answered_under_the_sessions_board(string rest)
    {
        _workspace.Write("index.html", "<p>workspace</p>");
        _ = _store.Save(Session, new MockupOrder("home", "<h1>Home</h1>"));
        _server.Sessions!.Open(Session);

        FileReply reply = _server.Answer(Head(BoardAddress.MockupsOf(Session) + rest));

        Assert.NotEqual(200, reply.Code);
    }

    [Fact]
    public void A_session_spelt_another_way_or_without_the_key_is_not_answered()
    {
        _ = _store.Save(Session, new MockupOrder("home", "<h1>Home</h1>"));
        _server.Sessions!.Open(Session);
        string board = BoardAddress.MockupsOf(Session);

        Assert.Equal(404, _server.Answer(Head(board.ToUpperInvariant())).Code);
        Assert.Equal(403, _server.Answer($"GET {board} HTTP/1.1\r\nHost: 127.0.0.1:{_server.Port.ToString(CultureInfo.InvariantCulture)}").Code);
    }

    [Fact]
    public async Task The_list_names_each_mockup_at_its_latest_version_and_waits_for_the_next_save()
    {
        _ = _store.Save(Session, new MockupOrder("home", "<h1>1</h1>"));
        _ = _store.Save(Session, new MockupOrder("home", "<h1>2</h1>"));
        _ = _store.Save(Session, new MockupOrder("card", "<p>card</p>", Width: 400, Height: 300));
        _server.Sessions!.Open(Session);

        JsonElement list = Json(_server.Answer(Head(BoardAddress.MockupsOf(Session) + "list")));
        JsonElement[] frames = [.. list.GetProperty("frames").EnumerateArray()];

        Assert.Equal(BoardLayouts.MockupsFolderOf(Session), list.GetProperty("folder").GetString());
        Assert.Equal(["card.html", "home.html"], frames.Select(static frame => frame.GetProperty("file").GetString()), StringComparer.Ordinal);
        Assert.Equal(("2", 2, true, 720), (frames[1].GetProperty("stamp").GetString(), frames[1].GetProperty("versions").GetInt32(), frames[1].GetProperty("measured").GetBoolean(), frames[1].GetProperty("width").GetInt32()));
        Assert.Equal((400, 300, false), (frames[0].GetProperty("width").GetInt32(), frames[0].GetProperty("height").GetInt32(), frames[0].GetProperty("measured").GetBoolean()));
        Assert.NotEqual(frames[0].GetProperty("x").GetDouble(), frames[1].GetProperty("x").GetDouble());

        long seen = list.GetProperty("version").GetInt64();
        FileReply waiting = _server.Answer(Head(BoardAddress.MockupsOf(Session) + "list?after=" + seen.ToString(CultureInfo.InvariantCulture)));
        Assert.NotNull(waiting.Later);
        Task<FileReply> next = waiting.Later!(TestContext.Current.CancellationToken);
        Assert.False(next.IsCompleted);
        _ = _store.Save(Session, new MockupOrder("home", "<h1>3</h1>"));
        JsonElement later = Json(await next.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal("3", later.GetProperty("frames").EnumerateArray().Single(static frame => string.Equals(frame.GetProperty("file").GetString(), "home.html", StringComparison.Ordinal)).GetProperty("stamp").GetString());
    }

    [Fact]
    public void The_boards_layout_is_kept_with_the_mockups_and_a_frame_not_named_keeps_its_place()
    {
        _ = _store.Save(Session, new MockupOrder("home", "<h1>1</h1>"));
        _ = _store.Save(Session, new MockupOrder("card", "<p>card</p>"));
        _server.Sessions!.Open(Session);
        _ = _server.Answer(Head(BoardAddress.MockupsOf(Session) + "list"));

        _server.Sessions.Save(Session, new BoardLayoutBody([new BoardFrameBody("home.html", 5000, 6000, 700, 500)], new BoardViewBody(1, 2, 0.5)));
        JsonElement list = Json(_server.Answer(Head(BoardAddress.MockupsOf(Session) + "list")));
        JsonElement home = list.GetProperty("frames").EnumerateArray().Single(static frame => string.Equals(frame.GetProperty("file").GetString(), "home.html", StringComparison.Ordinal));

        Assert.Equal((5000, 6000, 700, true), (home.GetProperty("x").GetInt32(), home.GetProperty("y").GetInt32(), home.GetProperty("width").GetInt32(), home.GetProperty("sized").GetBoolean()));
        Assert.Equal(2, _store.Layout(Session)!.Frames.Count);
        Assert.Equal(0.5, list.GetProperty("view").GetProperty("zoom").GetDouble());
        Assert.Throws<Ag1Exception>(() => _server.Sessions.Save(Other, new BoardLayoutBody([])));
    }

    /// <summary>What wrapping the script adds around it: the tags and line ends of a document's, the CDATA section of an SVG's.</summary>
    private static int Added(MockupKind kind) => kind == MockupKind.Svg ? "<script><![CDATA[\n]]></script>\n".Length : "\n<script>\n</script>\n".Length;

    private static string Text(FileReply reply) => Encoding.UTF8.GetString(reply.Body ?? []);

    private static JsonElement Json(FileReply reply)
    {
        Assert.Equal(200, reply.Code);
        using JsonDocument document = JsonDocument.Parse(reply.Body);
        return document.RootElement.Clone();
    }

    private string Head(string target) =>
        $"GET {target} HTTP/1.1\r\nHost: 127.0.0.1:{_server.Port.ToString(CultureInfo.InvariantCulture)}\r\n{WorkspaceFileServer.KeyHeader}: {_server.Key}";
}
