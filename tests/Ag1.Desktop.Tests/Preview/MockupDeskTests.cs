using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// The mockup tool on the desktop's side (the owner's request of 2026-12-10), over a fake browser whose board says what the test writes: a
/// mockup call brings the session's board forward, loaded once and then told which mockup to show, and answers once that version has loaded,
/// with its script errors and the other mockups; the session's board names its mockups by name, and the model reads one by its name; a
/// click on a frame of the session's board never attaches its file; and the board's state carries each mockup's version, both or neither.
/// </summary>
public sealed class MockupDeskTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private const string Origin = "http://127.0.0.1:50123";
    private static readonly string Folder = BoardLayouts.MockupsFolderOf(Session);
    private static readonly string Board = Origin + "/" + Folder + "/";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string State(params (string File, int Version, int Versions, bool Loaded)[] frames) =>
        """{"type":"state","view":{"x":48,"y":60,"zoom":0.5},"selected":null,"frames":["""
        + string.Join(',', frames.Select(static (frame, index) =>
            $$"""{"file":"{{frame.File}}","x":{{index * 1000}},"y":0,"width":960,"height":600,"sized":false,"title":"{{frame.File[..^5]}}","loaded":{{(frame.Loaded ? "true" : "false")}},"version":{{frame.Version}},"versions":{{frame.Versions}}}"""))
        + "]}";

    private static (PreviewDesk Desk, FakeBrowser Browser) Desk(string firstState, TimeProvider? time = null)
    {
        var desk = new PreviewDesk(new InlineUi(), time);
        var browser = new FakeBrowser();
        desk.Show(browser);
        browser.Frames[Board + "home.html?v=1"] = """{"title":"Home","url":"http://127.0.0.1:50123/x","text":"Welcome home","cut":0,"canvases":[]}""";
        browser.Loading = address =>
        {
            if (string.Equals(address.AbsoluteUri, Board, StringComparison.Ordinal))
            {
                desk.Said("{\"type\":\"ready\",\"folder\":\"" + Folder + "\"}");
                desk.Said(firstState);
            }
        };
        return (desk, browser);
    }

    private static PreviewRequestBody Show(string name, int version) =>
        new("m" + version, Session, PreviewActions.Mockup, Board, Origin, Name: PreviewActions.MockupsTarget, TimeoutMs: 20_000, Key: "k3y", Board: Folder, Frame: name + ".html", Version: version);

    [Fact]
    public async Task A_mockup_brings_the_sessions_board_forward_and_answers_once_its_version_loaded()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk(State(("card.html", 2, 2, true), ("home.html", 1, 1, true)));

        PreviewAnswerBody shown = await desk.RunAsync(Show("home", 1), Ct);

        Assert.Equal([new Uri(Board)], browser.Loaded);
        Assert.Null(shown.Refusal);
        Assert.Equal("It loaded with no script errors.\nAlso on the board: card v2 960x600, loaded, no script errors.", shown.Text!.ReplaceLineEndings("\n"));
        Assert.Contains(BoardMessages.Show("home.html", 1), browser.Posted, StringComparer.Ordinal);
        Assert.Equal(("Mockups", true), (desk.Page.Heading, desk.Page.IsBoard));
    }

    [Fact]
    public async Task A_revision_is_shown_on_the_board_already_there_and_its_script_errors_are_quoted()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk(State(("home.html", 1, 1, true)));
        _ = await desk.RunAsync(Show("home", 1), Ct);

        Task<PreviewAnswerBody> revised = desk.RunAsync(Show("home", 2), Ct);
        desk.Said(State(("home.html", 1, 2, true)));
        Assert.False(revised.IsCompleted);
        desk.Page.Logged(new PreviewLine("error", "Uncaught ReferenceError: start is not defined", "home.html:12", "home.html"));
        desk.Said(State(("home.html", 2, 2, true)));
        PreviewAnswerBody answer = await revised;

        Assert.Single(browser.Loaded);
        Assert.Equal(2, browser.Posted.Count(static posted => posted.Contains("\"type\":\"show\"", StringComparison.Ordinal)));
        Assert.Equal(
            "It loaded with 1 script error; fix it and show it again:\n[error] Uncaught ReferenceError: start is not defined (home.html:12)",
            answer.Text!.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task A_revision_that_loaded_before_the_show_request_keeps_its_own_diagnostics()
    {
        (PreviewDesk desk, _) = Desk(State(("home.html", 1, 1, true)));
        _ = await desk.RunAsync(Show("home", 1), Ct);
        desk.Page.Logged(new PreviewLine("error", "previous", Frame: "home.html"));
        desk.Page.Logged(new PreviewLine("error", "another frame", Frame: "card.html"));

        // The board follows the file list independently of the tool request. The new document can run first.
        desk.Page.FrameLoading("home.html");
        desk.Page.Logged(new PreviewLine("error", "from the revision", Frame: "home.html"));
        Task<PreviewAnswerBody> revised = desk.RunAsync(Show("home", 2), Ct);
        desk.Said(State(("home.html", 2, 2, true)));

        PreviewAnswerBody answer = await revised;
        Assert.Equal("It loaded with 1 script error; fix it and show it again:\n[error] from the revision", answer.Text!.ReplaceLineEndings("\n"));
        Assert.Equal("another frame", Assert.Single(desk.Page.TakeConsole("card.html")).Text);
    }

    [Fact]
    public async Task A_mockup_that_does_not_load_in_time_is_said_and_the_call_still_answers()
    {
        var time = new FakeTimeProvider();
        (PreviewDesk desk, _) = Desk(State(("home.html", 1, 1, false)), time);

        Task<PreviewAnswerBody> shown = desk.RunAsync(Show("home", 1), Ct);
        await Task.Yield();
        time.Advance(PreviewDesk.SettleTime + TimeSpan.FromSeconds(1));
        PreviewAnswerBody answer = await shown.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.StartsWith("It had not finished loading after", answer.Text, StringComparison.Ordinal);
        Assert.Contains("frame: home", answer.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_model_reads_a_mockup_by_its_name_and_the_board_lists_mockups_by_name_and_version()
    {
        (PreviewDesk desk, _) = Desk(State(("home.html", 1, 3, true)));
        _ = await desk.RunAsync(Show("home", 1), Ct);

        PreviewAnswerBody byName = await desk.RunAsync(new PreviewRequestBody("r", Session, PreviewActions.Text, TimeoutMs: 10_000, Frame: "home"), Ct);
        PreviewAnswerBody byFile = await desk.RunAsync(new PreviewRequestBody("r", Session, PreviewActions.Text, TimeoutMs: 10_000, Frame: "home.html"), Ct);
        PreviewAnswerBody missing = await desk.RunAsync(new PreviewRequestBody("r", Session, PreviewActions.Text, TimeoutMs: 10_000, Frame: "about"), Ct);
        PreviewAnswerBody board = await desk.RunAsync(new PreviewRequestBody("r", Session, PreviewActions.Text, TimeoutMs: 10_000), Ct);

        Assert.Contains("Welcome home", byName.Text, StringComparison.Ordinal);
        Assert.Contains("Welcome home", byFile.Text, StringComparison.Ordinal);
        Assert.Equal("The mockup board has no mockup about, so nothing was read. Read the board with text to see its mockups' names.", missing.Refusal);
        Assert.Equal(
            "The mockup board: 1 mockup, zoom 50%.\nhome v1 of 3 960x600, loaded, no script errors\nGive frame: a mockup's name to read one with text, tree, console, script or picture.",
            board.Text!.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task A_click_on_a_frame_of_the_sessions_board_attaches_no_file()
    {
        (PreviewDesk desk, _) = Desk(State(("home.html", 1, 1, true)));
        _ = await desk.RunAsync(Show("home", 1), Ct);
        int picked = 0;
        desk.Picked += (_, _) => picked++;

        desk.Said("""{"type":"pick","file":"home.html"}""");

        Assert.Equal(0, picked);
    }

    [Theory]
    [InlineData(""","version":1""")]
    [InlineData(""","versions":1""")]
    [InlineData(""","version":0,"versions":1""")]
    [InlineData(""","version":2,"versions":1""")]
    [InlineData(""","version":1,"versions":31""")]
    [InlineData(""","version":"1","versions":1""")]
    [InlineData(""","version":1.5,"versions":2""")]
    public void A_frames_version_comes_with_its_count_within_bounds_or_the_state_is_ignored(string members)
    {
        string state = """{"type":"state","view":{"x":0,"y":0,"zoom":1},"selected":null,"frames":[{"file":"home.html","x":0,"y":0,"width":960,"height":600,"sized":false,"title":"Home","loaded":true"""
            + members + "}]}";

        Assert.Null(BoardMessages.Parse(state));
    }

    [Fact]
    public void A_frames_version_and_count_are_read_and_a_folders_frame_has_neither()
    {
        var withVersions = (BoardState)BoardMessages.Parse(State(("home.html", 2, 3, true)))!;
        var folders = (BoardState)BoardMessages.Parse("""{"type":"state","view":{"x":0,"y":0,"zoom":1},"selected":null,"frames":[{"file":"home.html","x":0,"y":0,"width":960,"height":600,"sized":false,"title":"Home","loaded":true}]}""")!;

        Assert.Equal((2, 3), (withVersions.Frames[0].Version, withVersions.Frames[0].Versions));
        Assert.Equal((null, 0), (folders.Frames[0].Version, folders.Frames[0].Versions));
        Assert.Equal("""{"type":"show","file":"home.html","version":2}""", BoardMessages.Show("home.html", 2));
    }
}
