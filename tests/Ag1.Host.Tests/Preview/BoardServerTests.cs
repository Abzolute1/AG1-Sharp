using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Host.Preview;
using Ag1.Host.Preview.Board;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Host.Tests.Preview;

/// <summary>
/// The mockup board on the file server (design spec P9.0b, plan revision 177): the harness's own page, script, style and listing under
/// <c>/.ag1s/</c>, which no workspace file can stand in for, however the address is written, and which answer for a folder opened as a
/// board alone, never for a link, for <c>..</c>, or for another folder; the listing of a folder's mockups with the size and title each
/// declares and a free place for each new one, kept at once and never moved; a removed file forgotten; a board that has seen the latest
/// listing waiting for the next change instead of asking again and again; and a layout from the desktop kept with the frames it did not
/// name yet.
/// </summary>
public sealed class BoardServerTests : IAsyncDisposable
{
    private const string Phone = """<!doctype html><html><head><meta name="ag1s-frame" content="width=390,height=844"><title>Phone &amp; sign in</title></head><body>Sign in</body></html>""";
    private const string Logo = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 640 480"><title>Logo</title><rect width="640" height="480"/></svg>""";

    private readonly TestWorkspace _workspace = new();
    private readonly Dictionary<string, BoardLayoutBody> _kept = new(StringComparer.OrdinalIgnoreCase);
    private readonly WorkspaceFileServer _server;

    public BoardServerTests()
    {
        _workspace.Write("mockups/home.html", "<!doctype html><title>Home</title><h1>Home</h1>");
        _workspace.Write("mockups/phone.html", Phone);
        _workspace.Write("mockups/logo.svg", Logo);
        _workspace.Write("mockups/notes.txt", "not a mockup");
        _workspace.Write("mockups/.hidden.html", "<p>hidden</p>");
        _workspace.Write("mockups/old/older.html", "<p>in a subfolder</p>");
        _workspace.Write("other/page.html", "<p>other</p>");
        _workspace.Write(".ag1s/board/mockups/index.html", "<p>a workspace file posing as the board</p>");
        _workspace.Write(".ag1s/board.js", "alert('a workspace file posing as the board script')");
        File.WriteAllText(Path.Combine(_workspace.Outside, "outside.html"), "<p>outside</p>");
        _workspace.Junction("linked", _workspace.Outside);
        WorkspaceHandle? handle = _workspace.Open();
        try
        {
            _server = WorkspaceFileServer.Start(handle, folder => _kept.GetValueOrDefault(folder), (folder, layout) => _kept[folder] = layout);
            handle = null;
        }
        finally
        {
            handle?.Dispose();
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _workspace.Dispose();
    }

    [Fact]
    public void The_boards_page_is_the_harnesss_own_under_its_own_strict_policy_for_an_opened_folder_alone()
    {
        FileReply before = _server.Answer(Head("/.ag1s/board/mockups/"));
        Assert.True(_server.Boards.Open("mockups"));
        FileReply page = _server.Answer(Head("/.ag1s/board/mockups/"));
        FileReply script = _server.Answer(Head("/.ag1s/board.js"));
        FileReply style = _server.Answer(Head("/.ag1s/board.css"));
        FileReply icon = _server.Answer(Head("/.ag1s/board.svg"));

        Assert.Equal(404, before.Code);
        Assert.Equal((200, "image/svg+xml", BoardPage.Policy), (icon.Code, icon.Type, icon.Policy));
        Assert.Contains("<link rel=\"icon\" href=\"/.ag1s/board.svg\"", Text(page), StringComparison.Ordinal);
        Assert.Equal((200, "text/html; charset=utf-8"), (page.Code, page.Type));
        Assert.Contains("<script src=\"/.ag1s/board.js\" defer></script>", Text(page), StringComparison.Ordinal);
        Assert.Equal(BoardPage.Policy, page.Policy);
        Assert.Contains("default-src 'none'; script-src 'self'; style-src 'self'", page.Policy, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", page.Policy, StringComparison.Ordinal);
        Assert.Equal((200, "text/javascript; charset=utf-8", BoardPage.Policy), (script.Code, script.Type, script.Policy));
        Assert.Contains("'use strict'", Text(script), StringComparison.Ordinal);
        Assert.Equal((200, "text/css; charset=utf-8"), (style.Code, style.Type));
        Assert.Equal("http://127.0.0.1:" + _server.Port.ToString(CultureInfo.InvariantCulture) + "/.ag1s/board/mockups/", _server.BoardOf("mockups"));
    }

    [Theory]
    [InlineData("/.ag1s/board.js")]
    [InlineData("/.AG1S/board.js")]
    [InlineData("/%2eag1s/board.js")]
    [InlineData("/%2Eag1s%2Fboard.js")]
    [InlineData("/.ag1s/board/mockups/")]
    [InlineData("/.Ag1s/board/mockups/")]
    public void No_workspace_file_stands_in_for_the_board_however_the_address_is_written(string target)
    {
        Assert.True(_server.Boards.Open("mockups"));

        FileReply reply = _server.Answer(Head(target));

        Assert.Equal(200, reply.Code);
        Assert.Null(reply.File);
        Assert.DoesNotContain("posing", Text(reply), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/.ag1s/board/other/")]
    [InlineData("/.ag1s/list/other/")]
    [InlineData("/.ag1s/board/linked/")]
    [InlineData("/.ag1s/list/linked/")]
    [InlineData("/.ag1s/board/../mockups/")]
    [InlineData("/.ag1s/board/%2e%2e/mockups/")]
    [InlineData("/.ag1s/list/mockups/../../outside/")]
    [InlineData("/.ag1s/list/mockups/%2e%2e%2f%2e%2e%2foutside/")]
    [InlineData("/.ag1s/board/mockups")]
    [InlineData("/.ag1s/board/mockups/index.html")]
    [InlineData("/.ag1s/board/.git/")]
    [InlineData("/.ag1s/board/.ag1s/")]
    [InlineData("/.ag1s/list/mockups/?after=x")]
    [InlineData("/.ag1s/list/mockups/?after=-1")]
    [InlineData("/.ag1s/board%5cmockups/")]
    [InlineData("/.ag1s/board.js/")]
    [InlineData("/.ag1s/state")]
    [InlineData("/.ag1s/")]
    [InlineData("/.ag1s")]
    public void The_reserved_addresses_answer_for_nothing_but_the_opened_folder(string target)
    {
        Assert.True(_server.Boards.Open("mockups"));

        FileReply reply = _server.Answer(Head(target));

        Assert.Equal(404, reply.Code);
        Assert.Null(reply.File);
        Assert.Null(reply.Later);
    }

    [Fact]
    public void A_link_or_a_folder_of_the_harness_is_never_opened_as_a_board()
    {
        Assert.False(_server.Boards.Open("linked"));
        Assert.False(_server.Boards.Open("missing"));
        Assert.Null(BoardLayouts.FolderOf(".git"));
        Assert.Null(BoardLayouts.FolderOf(".ag1s/x"));
        Assert.Null(BoardLayouts.FolderOf("../outside"));
        Assert.Null(BoardLayouts.FolderOf("C:/Windows"));
        Assert.Equal("design/mockups", BoardLayouts.FolderOf("\\design\\mockups\\"));
    }

    [Fact]
    public void The_listing_has_each_mockup_with_its_declared_size_and_title_and_a_place_none_crowding_another()
    {
        Assert.True(_server.Boards.Open("mockups"));

        JsonElement list = List(null);
        JsonElement[] frames = [.. list.GetProperty("frames").EnumerateArray()];

        Assert.Equal("home.html logo.svg phone.html", string.Join(" ", frames.Select(static frame => frame.GetProperty("file").GetString())));
        Assert.Equal((1280, 800, "Home"), Size(frames[0]));
        Assert.Equal((640, 480, "Logo"), Size(frames[1]));
        Assert.Equal((390, 844, "Phone & sign in"), Size(frames[2]));
        Assert.Equal(JsonValueKind.Null, list.GetProperty("view").ValueKind);
        Assert.Equal(3, _server.Boards.Count("mockups"));
        BoardBox[] boxes = [.. frames.Select(Box)];
        Assert.All(boxes, box => Assert.DoesNotContain(boxes, other => !other.Equals(box) && box.Crowds(other, 0)));

        // The places were kept at once: listed again, every frame is where it was.
        Assert.Equal<BoardBox>(boxes, List(null).GetProperty("frames").EnumerateArray().Select(Box));
        Assert.Equal(3, _kept["mockups"].Frames.Count);
    }

    [Fact]
    public void A_new_file_gets_a_free_place_without_moving_the_others_and_a_removed_files_frame_and_place_go()
    {
        Assert.True(_server.Boards.Open("mockups"));
        Dictionary<string, BoardBox> before = Boxes(List(null));

        _workspace.Write("mockups/settings.html", "<title>Settings</title>");
        Dictionary<string, BoardBox> added = Boxes(List(null));
        File.Delete(Path.Combine(_workspace.Root, "mockups", "phone.html"));
        Dictionary<string, BoardBox> removed = Boxes(List(null));

        Assert.All(before, pair => Assert.Equal(pair.Value, added[pair.Key]));
        Assert.DoesNotContain(added.Values, box => !box.Equals(added["settings.html"]) && box.Crowds(added["settings.html"], 0));
        Assert.Equal("home.html logo.svg settings.html", string.Join(" ", removed.Keys.Order(StringComparer.Ordinal)));
        Assert.All(removed, pair => Assert.Equal(added[pair.Key], pair.Value));
        Assert.DoesNotContain(_kept["mockups"].Frames, static frame => string.Equals(frame.File, "phone.html", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_board_that_has_seen_the_latest_listing_waits_for_the_next_change()
    {
        Assert.True(_server.Boards.Open("mockups"));
        long version = List(null).GetProperty("version").GetInt64();

        FileReply waiting = _server.Boards.List("mockups", version);
        Assert.NotNull(waiting.Later);
        Task<FileReply> answered = waiting.Later!(Ct);
        bool early = answered.IsCompleted;
        _workspace.Write("mockups/home.html", "<title>Home</title><h1>Home, rewritten</h1>");
        FileReply changed = await answered.WaitAsync(TimeSpan.FromSeconds(20), Ct);

        Assert.False(early);
        using JsonDocument after = JsonDocument.Parse(changed.Body);
        Assert.True(after.RootElement.GetProperty("version").GetInt64() > version);
        Assert.Null(_server.Boards.List("mockups", version - 1).Later);
    }

    [Fact]
    public async Task A_waiting_listing_ends_when_the_browser_goes()
    {
        Assert.True(_server.Boards.Open("mockups"));
        long version = List(null).GetProperty("version").GetInt64();
        using var gone = new CancellationTokenSource();

        Task<FileReply> answered = _server.Boards.List("mockups", version).Later!(gone.Token);
        await gone.CancelAsync();
        FileReply reply = await answered.WaitAsync(TimeSpan.FromSeconds(20), Ct);

        Assert.Equal(200, reply.Code);
    }

    [Fact]
    public void A_layout_from_the_desktop_is_kept_with_the_frames_it_did_not_name_yet()
    {
        Assert.True(_server.Boards.Open("mockups"));
        Dictionary<string, BoardBox> listed = Boxes(List(null));

        _server.Boards.Save("mockups", new BoardLayoutBody([new BoardFrameBody("home.html", 5000, 3000, 900, 600)], new BoardViewBody(-120, 40, 0.75)));
        JsonElement after = List(null);

        Assert.Equal((-120, 40, 0.75), (after.GetProperty("view").GetProperty("x").GetDouble(), after.GetProperty("view").GetProperty("y").GetDouble(), after.GetProperty("view").GetProperty("zoom").GetDouble()));
        Dictionary<string, BoardBox> boxes = Boxes(after);
        Assert.Equal(new BoardBox(5000, 3000, 900, 600), boxes["home.html"]);
        Assert.True(after.GetProperty("frames").EnumerateArray().First().GetProperty("sized").GetBoolean());
        Assert.Equal(listed["phone.html"], boxes["phone.html"]);
        Assert.Equal(listed["logo.svg"], boxes["logo.svg"]);
    }

    [Fact]
    public void A_layout_out_of_bounds_or_for_a_folder_not_opened_is_refused_and_not_kept()
    {
        Assert.True(_server.Boards.Open("mockups"));
        _ = List(null);
        BoardLayoutBody kept = _kept["mockups"];

        Assert.Throws<Ag1.Domain.Errors.Ag1Exception>(() => _server.Boards.Save("mockups", new BoardLayoutBody([], new BoardViewBody(0, 0, 40))));
        Assert.Throws<Ag1.Domain.Errors.Ag1Exception>(() => _server.Boards.Save("mockups", new BoardLayoutBody([new BoardFrameBody("../x.html", 0, 0)])));
        Assert.Throws<Ag1.Domain.Errors.Ag1Exception>(() => _server.Boards.Save("other", new BoardLayoutBody([])));
        Assert.Same(kept, _kept["mockups"]);
        Assert.False(_kept.ContainsKey("other"));
    }

    private JsonElement List(long? after)
    {
        FileReply reply = _server.Answer(Head("/.ag1s/list/mockups/" + (after is { } version ? "?after=" + version.ToString(CultureInfo.InvariantCulture) : string.Empty)));
        Assert.Equal((200, "application/json; charset=utf-8"), (reply.Code, reply.Type));
        using JsonDocument document = JsonDocument.Parse(reply.Body);
        return document.RootElement.Clone();
    }

    private static (int, int, string) Size(JsonElement frame) =>
        (frame.GetProperty("width").GetInt32(), frame.GetProperty("height").GetInt32(), frame.GetProperty("title").GetString()!);

    private static BoardBox Box(JsonElement frame) =>
        new(frame.GetProperty("x").GetDouble(), frame.GetProperty("y").GetDouble(), frame.GetProperty("width").GetDouble(), frame.GetProperty("height").GetDouble());

    private static Dictionary<string, BoardBox> Boxes(JsonElement list) =>
        list.GetProperty("frames").EnumerateArray().ToDictionary(static frame => frame.GetProperty("file").GetString()!, Box, StringComparer.Ordinal);

    private static string Text(FileReply reply) => Encoding.UTF8.GetString(reply.Body ?? []);

    private string Head(string target) =>
        $"GET {target} HTTP/1.1\r\nHost: 127.0.0.1:{_server.Port.ToString(CultureInfo.InvariantCulture)}\r\n{WorkspaceFileServer.KeyHeader}: {_server.Key}";
}
