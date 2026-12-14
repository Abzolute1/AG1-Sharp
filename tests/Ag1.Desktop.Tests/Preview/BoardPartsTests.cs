using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Preview;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// The parts of the mockup board on the desktop's side (design spec P9.0b, plan revision 177): the strict schema of what the board says,
/// and what the desktop says to it; which frame each script context and DevTools session belongs to; and which addresses are a board's
/// mockups.
/// </summary>
public sealed class BoardPartsTests
{
    private const string Frame = """{"file":"home.html","x":0,"y":0,"width":1280,"height":800,"sized":false,"title":"Home","loaded":true}""";

    private static readonly PreviewBoard Board = new("mockups", new Uri("http://127.0.0.1:50123/.ag1s/board/mockups/"));

    private static Func<string, bool> Is(string file) => address => string.Equals(Board.MockupOf(address), file, StringComparison.Ordinal);

    [Fact]
    public void Each_of_the_boards_four_messages_is_read()
    {
        Assert.Equal(new BoardReady("mockups"), BoardMessages.Parse("""{"type":"ready","folder":"mockups"}"""));
        Assert.Equal(new BoardPick("home.html"), BoardMessages.Parse("""{"type":"pick","file":"home.html"}"""));
        Assert.Equal(new BoardPick(null), BoardMessages.Parse("""{"type":"pick","file":null}"""));
        Assert.Null(BoardMessages.Parse("""{"type":"mention","file":"home.html"}"""));
        Assert.Equal(new BoardOpen("logo.svg"), BoardMessages.Parse("""{"type":"open","file":"logo.svg"}"""));
        BoardState state = Assert.IsType<BoardState>(BoardMessages.Parse("""{"type":"state","view":{"x":-12.5,"y":40,"zoom":0.25},"selected":"home.html","frames":[""" + Frame + "]}"));
        Assert.Equal((new BoardViewBody(-12.5, 40, 0.25), "home.html"), (state.View, state.Selected));
        Assert.Equal(new BoardFrameState("home.html", 0, 0, 1280, 800, false, "Home", true), Assert.Single(state.Frames));
    }

    [Fact]
    public void A_frame_stopped_by_the_boards_policy_is_reported_by_its_web_address_alone()
    {
        Assert.Equal(new BoardAway("https://example.org/"), BoardMessages.Parse("""{"type":"away","address":"https://example.org/"}"""));
        Assert.Null(BoardMessages.Parse("""{"type":"away","address":"javascript:alert(1)"}"""));
        Assert.Null(BoardMessages.Parse("""{"type":"away","address":"example.org"}"""));
        Assert.Null(BoardMessages.Parse("""{"type":"away","address":"https://example.org/","file":"home.html"}"""));
        Assert.Null(BoardMessages.Parse("""{"type":"away","address":"https://example.org/""" + new string('a', 2_100) + "\"}"));
    }

    [Fact]
    public void Only_the_key_scripts_own_console_line_with_this_runs_key_is_a_key()
    {
        string key = PreviewKeys.NewKey();
        static string Line(string text, string type = "debug") => $$"""{"type":"{{type}}","args":[{"type":"string","value":"{{text}}"}],"executionContextId":1}""";

        Assert.Equal(PreviewKeys.Wide, PreviewKeys.Of(Line("ag1s-key " + key + " wide"), key));
        Assert.Equal(PreviewKeys.Escape, PreviewKeys.Of(Line("ag1s-key " + key + " escape"), key));
        Assert.Null(PreviewKeys.Of(Line("ag1s-key " + PreviewKeys.NewKey() + " wide"), key));
        Assert.Null(PreviewKeys.Of(Line("ag1s-key " + key + " wide", "log"), key));
        Assert.Null(PreviewKeys.Of(Line("ag1s-key " + key + " eval"), key));
        Assert.Null(PreviewKeys.Of(Line("ag1s-key  wide"), key));
        Assert.Null(PreviewKeys.Of("""{"type":"debug","args":[{"type":"string","value":"a"},{"type":"string","value":"b"}]}""", key));

        string script = PreviewKeys.Script(key);
        Assert.Contains("'ag1s-key " + key + " '", script, StringComparison.Ordinal);
        Assert.Contains("e.isTrusted", script, StringComparison.Ordinal);
        Assert.Equal(32, key.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("\"ready\"")]
    [InlineData("""{"type":"ready"}""")]
    [InlineData("""{"type":"ready","folder":"mockups","more":1}""")]
    [InlineData("""{"type":"ready","folder":"mockups","folder":"other"}""")]
    [InlineData("""{"type":"eval","code":"alert(1)"}""")]
    [InlineData("""{"type":"wide","file":"home.html"}""")]
    [InlineData("""{"type":"pick","file":"../secret.html"}""")]
    [InlineData("""{"type":"pick","file":"sub/home.html"}""")]
    [InlineData("""{"type":"pick","file":"notes.txt"}""")]
    [InlineData("""{"type":"pick","file":7}""")]
    [InlineData("""{"type":"open","file":7}""")]
    [InlineData("""{"type":"state","view":{"x":0,"y":0,"zoom":5},"selected":null,"frames":[]}""")]
    [InlineData("""{"type":"state","view":{"x":0,"y":0,"zoom":0.01},"selected":null,"frames":[]}""")]
    [InlineData("""{"type":"state","view":{"x":1e7,"y":0,"zoom":1},"selected":null,"frames":[]}""")]
    [InlineData("""{"type":"state","view":{"x":0,"y":0,"zoom":1,"w":1},"selected":null,"frames":[]}""")]
    [InlineData("""{"type":"state","view":{"x":0,"y":0,"zoom":1},"selected":"other.html","frames":[]}""")]
    [InlineData("""{"type":"state","view":{"x":0,"y":0,"zoom":1},"selected":null,"frames":{}}""")]
    [InlineData("""{"type":"state","view":{"x":0,"y":0,"zoom":1},"selected":null,"frames":[{"file":"home.html","x":0,"y":0,"width":10,"height":800,"sized":false,"title":"","loaded":true}]}""")]
    [InlineData("""{"type":"state","view":{"x":0,"y":0,"zoom":1},"selected":null,"frames":[{"file":"home.html","x":0,"y":0,"width":1280,"height":800,"sized":"no","title":"","loaded":true}]}""")]
    [InlineData("""{"type":"state","view":{"x":0,"y":0,"zoom":1},"selected":null,"frames":[{"file":"home.html","x":0,"y":0,"width":1280,"height":800,"sized":false,"loaded":true}]}""")]
    public void Anything_out_of_the_boards_shapes_is_no_message(string? json) =>
        Assert.Null(BoardMessages.Parse(json));

    [Fact]
    public void Two_frames_of_one_file_a_title_too_long_or_a_message_too_large_are_no_message()
    {
        string twice = """{"type":"state","view":{"x":0,"y":0,"zoom":1},"selected":null,"frames":[""" + Frame + "," + Frame.Replace("home.html", "HOME.html", StringComparison.Ordinal) + "]}";
        string titled = """{"type":"state","view":{"x":0,"y":0,"zoom":1},"selected":null,"frames":[""" + Frame.Replace("\"Home\"", "\"" + new string('t', 121) + "\"", StringComparison.Ordinal) + "]}";
        string large = """{"type":"ready","folder":"mockups","pad":""" + "\"" + new string(' ', BoardMessages.MostCharacters) + "\"}";
        string deep = """{"type":"ready","folder":""" + new string('[', 20) + new string(']', 20) + "}";

        Assert.Null(BoardMessages.Parse(twice));
        Assert.Null(BoardMessages.Parse(titled));
        Assert.Null(BoardMessages.Parse(large));
        Assert.Null(BoardMessages.Parse(deep));
    }

    [Fact]
    public void The_host_keeps_each_frames_place_and_only_the_size_the_owner_gave()
    {
        var state = new BoardState(new BoardViewBody(1, 2, 0.5), "a.html", [new BoardFrameState("a.html", 10, 20, 1280, 800, false, "A", true), new BoardFrameState("b.html", 30, 40, 500, 600, true, "B", false)]);

        BoardLayoutBody layout = BoardMessages.Layout(state);

        Assert.Equal(new BoardViewBody(1, 2, 0.5), layout.View);
        Assert.Equal([new BoardFrameBody("a.html", 10, 20), new BoardFrameBody("b.html", 30, 40, 500, 600)], layout.Frames);
        Assert.Null(BoardLayouts.Problem(layout));
    }

    [Fact]
    public void What_the_desktop_says_to_the_board_is_written_in_its_few_shapes_with_names_as_text()
    {
        Assert.Equal("{\"type\":\"select\",\"file\":\"a\\u0022b\\u003Cs\\u003E.html\"}", BoardMessages.Select("a\"b<s>.html"));
        Assert.Equal("""{"type":"command","name":"fit"}""", BoardMessages.Command("fit"));
        Assert.Equal("""{"type":"marks","frames":[{"file":"a.html","text":"1 script error"}]}""", BoardMessages.Marks([("a.html", "1 script error")]));
        Assert.Equal("""{"type":"theme","dark":true,"colors":{"background":"#141414","select":"#78a9f0"}}""", BoardMessages.Theme(new Dictionary<string, string>(StringComparer.Ordinal) { ["select"] = "#78a9f0", ["background"] = "#141414" }, dark: true));
    }

    [Fact]
    public void A_frames_contexts_are_told_apart_in_the_pages_process_and_in_their_own()
    {
        var frames = new PreviewFrames();
        // The board itself, and home.html in the page's own process.
        frames.Seen(string.Empty, "Page.frameNavigated", """{"frame":{"id":"MAIN","url":"http://127.0.0.1:50123/.ag1s/board/mockups/"}}""");
        frames.Seen(string.Empty, "Runtime.executionContextCreated", """{"context":{"id":1,"auxData":{"isDefault":true,"frameId":"MAIN"}}}""");
        frames.Seen(string.Empty, "Page.frameNavigated", """{"frame":{"id":"F1","parentId":"MAIN","url":"http://127.0.0.1:50123/mockups/home.html?v=1"}}""");
        frames.Seen(string.Empty, "Runtime.executionContextCreated", """{"context":{"id":2,"auxData":{"isDefault":true,"frameId":"F1"}}}""");
        frames.Seen(string.Empty, "Runtime.executionContextCreated", """{"context":{"id":3,"auxData":{"isDefault":false,"frameId":"F1"}}}""");

        // phone.html in a process of its own: a session of its own, whose context 1 is not the page's context 1.
        frames.Seen(string.Empty, "Target.attachedToTarget", """{"sessionId":"S2","targetInfo":{"targetId":"F2","type":"iframe","url":"http://127.0.0.1:50123/mockups/phone.html?v=1"}}""");
        frames.Seen("S2", "Runtime.executionContextCreated", """{"context":{"id":1,"auxData":{"isDefault":true,"frameId":"F2"}}}""");

        Assert.Equal("http://127.0.0.1:50123/.ag1s/board/mockups/", frames.AddressOf(string.Empty, 1));
        Assert.Equal("http://127.0.0.1:50123/mockups/home.html?v=1", frames.AddressOf(string.Empty, 2));
        Assert.Null(frames.AddressOf(string.Empty, 3));
        Assert.Equal("http://127.0.0.1:50123/mockups/phone.html?v=1", frames.AddressOf("S2", 1));
        Assert.Equal("http://127.0.0.1:50123/mockups/phone.html?v=1", frames.AddressOf("S2"));
        Assert.Equal((string.Empty, 2L), frames.ContextOf(Is("home.html")));
        Assert.Equal(("S2", 1L), frames.ContextOf(Is("phone.html")));
        Assert.Equal(["S2"], frames.Sessions);
    }

    [Fact]
    public void The_newest_document_of_a_reloaded_frame_wins_and_a_gone_one_is_forgotten()
    {
        var frames = new PreviewFrames();
        frames.Seen(string.Empty, "Page.frameNavigated", """{"frame":{"id":"F1","url":"http://127.0.0.1:50123/mockups/home.html?v=1"}}""");
        frames.Seen(string.Empty, "Runtime.executionContextCreated", """{"context":{"id":2,"auxData":{"isDefault":true,"frameId":"F1"}}}""");
        frames.Seen(string.Empty, "Page.frameNavigated", """{"frame":{"id":"F9","url":"http://127.0.0.1:50123/mockups/home.html?v=2"}}""");
        frames.Seen(string.Empty, "Runtime.executionContextCreated", """{"context":{"id":7,"auxData":{"isDefault":true,"frameId":"F9"}}}""");
        (string, long)? newest = frames.ContextOf(Is("home.html"));
        frames.Seen(string.Empty, "Runtime.executionContextDestroyed", """{"executionContextId":7}""");
        frames.Seen(string.Empty, "Target.attachedToTarget", """{"sessionId":"S2","targetInfo":{"targetId":"F2","url":"http://127.0.0.1:50123/mockups/phone.html?v=1"}}""");
        frames.Seen("S2", "Runtime.executionContextCreated", """{"context":{"id":1,"auxData":{"isDefault":true,"frameId":"F2"}}}""");
        frames.Seen(string.Empty, "Target.detachedFromTarget", """{"sessionId":"S2"}""");

        Assert.Equal((string.Empty, 7L), newest);
        Assert.Equal((string.Empty, 2L), frames.ContextOf(Is("home.html")));
        Assert.Null(frames.ContextOf(Is("phone.html")));
        Assert.Empty(frames.Sessions);
        frames.Reset();
        Assert.Null(frames.AddressOf(string.Empty, 2));
    }

    [Theory]
    [InlineData("http://127.0.0.1:50123/mockups/home.html?v=3", "home.html")]
    [InlineData("http://127.0.0.1:50123/MOCKUPS/logo.svg", "logo.svg")]
    [InlineData("http://127.0.0.1:50123/mockups/my%20page.html", "my page.html")]
    [InlineData("http://127.0.0.1:50123/mockups/sub/home.html", null)]
    [InlineData("http://127.0.0.1:50123/mockups/app.js", null)]
    [InlineData("http://127.0.0.1:50123/other/home.html", null)]
    [InlineData("http://127.0.0.1:50124/mockups/home.html", null)]
    [InlineData("http://127.0.0.1:50123/.ag1s/board/mockups/", null)]
    [InlineData("not an address", null)]
    [InlineData(null, null)]
    public void Only_a_document_of_the_boards_folder_on_its_server_is_a_mockup(string? address, string? file) =>
        Assert.Equal(file, Board.MockupOf(address));

    [Fact]
    public void A_mockup_opens_alone_at_its_own_address()
    {
        var board = new PreviewBoard("design/phone screens", new Uri("http://127.0.0.1:50123/.ag1s/board/design/phone%20screens/"));

        Assert.Equal("http://127.0.0.1:50123/design/phone%20screens/sign%20in.html", board.AddressOf("sign in.html").AbsoluteUri);
        Assert.Equal("sign in.html", board.MockupOf(board.AddressOf("sign in.html").AbsoluteUri));
    }

    [Fact]
    public void A_console_line_of_a_frame_says_which()
    {
        Assert.Equal("[error in phone.html] boom (mockups/phone.html:3)", new PreviewLine("error", "boom", "mockups/phone.html:3", "phone.html").ToString());
        Assert.Equal("[log] hello", new PreviewLine("log", "hello").ToString());
    }

    [Fact]
    public void A_devtools_event_says_its_context_or_the_address_it_concerns()
    {
        Assert.Equal((4L, (string?)null), PreviewDevTools.Source(PreviewDevTools.ConsoleCalled, """{"type":"log","args":[],"executionContextId":4}"""));
        Assert.Equal((9L, "http://127.0.0.1:50123/mockups/a.html"), PreviewDevTools.Source(PreviewDevTools.ExceptionThrown, """{"exceptionDetails":{"text":"x","executionContextId":9,"url":"http://127.0.0.1:50123/mockups/a.html"}}"""));
        Assert.Equal(((long?)null, "http://127.0.0.1:50123/mockups/b.html"), PreviewDevTools.Source(PreviewDevTools.LogEntry, """{"entry":{"level":"error","text":"x","url":"http://127.0.0.1:50123/mockups/b.html"}}"""));
        Assert.Equal(((long?)null, (string?)null), PreviewDevTools.Source("Page.frameNavigated", "{}"));
    }
}
