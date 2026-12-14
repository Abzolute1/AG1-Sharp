using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// The mockup board on the desktop's side (design spec P9.0b, plan revision 177), over a fake browser whose board says what the test
/// writes: the model opens a folder and reads the board's frames; <c>text</c>, <c>tree</c>, <c>console</c> and <c>script</c> act on the
/// frame the model names and on no other, a frame's console lines are its own, and a board refuses in one sentence what needs a frame; the
/// owner's click on a frame names its file for the message box and a click on the empty board takes it out (plan revision 184); a mockup
/// opens at full size and the board comes back as it was; and the layout goes to the Host once a gesture has ended, once, and at once when
/// the board is left.
/// </summary>
public sealed class BoardDeskTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private const string Origin = "http://127.0.0.1:50123";
    private const string BoardAddress = Origin + "/.ag1s/board/mockups/";

    private const string ThreeFrames = """
        {"type":"state","view":{"x":48,"y":60,"zoom":0.5},"selected":null,"frames":[
          {"file":"home.html","x":0,"y":0,"width":1280,"height":800,"sized":false,"title":"Home","loaded":true},
          {"file":"phone.html","x":1376,"y":0,"width":390,"height":844,"sized":false,"title":"Phone","loaded":true},
          {"file":"logo.svg","x":1862,"y":0,"width":640,"height":480,"sized":false,"title":"","loaded":true}]}
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (PreviewDesk Desk, FakeBrowser Browser) Desk(TimeProvider? time = null)
    {
        var desk = new PreviewDesk(new InlineUi(), time);
        var browser = new FakeBrowser();
        desk.Show(browser);
        browser.Frames[Origin + "/mockups/home.html?v=1"] = """{"title":"Home","url":"http://127.0.0.1:50123/mockups/home.html?v=1","text":"Welcome home","cut":0,"canvases":[]}""";
        browser.Frames[Origin + "/mockups/phone.html?v=1"] = """{"title":"Phone","url":"http://127.0.0.1:50123/mockups/phone.html?v=1","text":"Sign in","cut":0,"canvases":[]}""";
        browser.Loading = address =>
        {
            if (string.Equals(address.AbsoluteUri, BoardAddress, StringComparison.Ordinal))
            {
                desk.Said("""{"type":"ready","folder":"mockups"}""");
                desk.Said(ThreeFrames);
            }
        };
        return (desk, browser);
    }

    private static PreviewRequestBody OpenBoard() =>
        new("r1", Session, PreviewActions.Open, BoardAddress, Origin, Name: "mockups/", TimeoutMs: 20_000, Key: "k3y", Board: "mockups");

    private static PreviewRequestBody Act(string action, string? frame = null, string? code = null) =>
        new("r2", Session, action, Code: code, TimeoutMs: 10_000, Frame: frame);

    [Fact]
    public async Task The_model_opens_a_folder_and_reads_its_frames_each_file_with_its_title_size_and_load()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();

        PreviewAnswerBody opened = await desk.RunAsync(OpenBoard(), Ct);
        PreviewAnswerBody listed = await desk.RunAsync(Act(PreviewActions.Text), Ct);

        Assert.Equal([new Uri(BoardAddress)], browser.Loaded);
        Assert.Null(opened.Refusal);
        Assert.Equal(
            """
            Opened the board of mockups/. The console has no errors or warnings.

            Board of mockups/: 3 mockups, zoom 50%.
            home.html "Home" 1280x800, loaded, no console errors
            logo.svg 640x480, loaded, no console errors
            phone.html "Phone" 390x844, loaded, no console errors
            Give frame: a file to read one frame with text, tree, console or script.
            """.ReplaceLineEndings("\n"),
            opened.Text!.ReplaceLineEndings("\n"));
        Assert.StartsWith("Board of mockups/: 3 mockups, zoom 50%.", listed.Text, StringComparison.Ordinal);
        Assert.Equal(("mockups/", true, "50%"), (desk.Page.Heading, desk.Page.IsBoard, desk.Page.Zoom));
    }

    [Fact]
    public async Task A_read_with_a_frame_acts_on_that_mockup_alone_by_its_name_or_its_path()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(OpenBoard(), Ct);
        browser.Evaluate = static _ => """{"result":{"type":"string","value":"clicked"}}""";

        PreviewAnswerBody home = await desk.RunAsync(Act(PreviewActions.Text, "home.html"), Ct);
        PreviewAnswerBody phone = await desk.RunAsync(Act(PreviewActions.Text, "mockups/phone.html"), Ct);
        PreviewAnswerBody script = await desk.RunAsync(Act(PreviewActions.Script, "phone.html", "document.querySelector('button').click(); return 'clicked'"), Ct);

        Assert.Contains("Welcome home", home.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Sign in", home.Text, StringComparison.Ordinal);
        Assert.Contains("Sign in", phone.Text, StringComparison.Ordinal);
        Assert.Equal("clicked", script.Text);
        Assert.Equal(Origin + "/mockups/phone.html?v=1", Assert.Single(browser.FrameScripts).Address);
    }

    [Fact]
    public async Task A_frame_that_reloaded_is_read_in_its_new_document()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(OpenBoard(), Ct);
        browser.Frames[Origin + "/mockups/home.html?v=2"] = """{"title":"Home","url":"http://127.0.0.1:50123/mockups/home.html?v=2","text":"Welcome back","cut":0,"canvases":[]}""";

        PreviewAnswerBody home = await desk.RunAsync(Act(PreviewActions.Text, "home.html"), Ct);

        Assert.Contains("Welcome back", home.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_needs_a_frame_names_none_another_or_one_not_loaded_is_refused_in_one_sentence()
    {
        (PreviewDesk desk, _) = Desk();
        _ = await desk.RunAsync(OpenBoard(), Ct);

        PreviewAnswerBody tree = await desk.RunAsync(Act(PreviewActions.Tree), Ct);
        PreviewAnswerBody script = await desk.RunAsync(Act(PreviewActions.Script, code: "1"), Ct);
        PreviewAnswerBody unknown = await desk.RunAsync(Act(PreviewActions.Text, "about.html"), Ct);
        PreviewAnswerBody notLoaded = await desk.RunAsync(Act(PreviewActions.Text, "logo.svg"), Ct);

        Assert.Equal("On the board, tree acts on one mockup: give frame, the mockup's file, such as home.html.", tree.Refusal);
        Assert.Equal("On the board, script acts on one mockup: give frame, the mockup's file, such as home.html.", script.Refusal);
        Assert.Equal("The board of mockups/ has no mockup about.html, so nothing was read. Read the board with text to see its frames.", unknown.Refusal);
        Assert.Equal("The frame logo.svg has not loaded yet, so nothing was read. Read it again in a moment.", notLoaded.Refusal);
    }

    [Fact]
    public async Task A_frame_whose_document_went_while_it_was_read_is_said_in_one_sentence()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(OpenBoard(), Ct);
        browser.FrameFails = new InvalidOperationException("The parameter is incorrect.");

        PreviewAnswerBody script = await desk.RunAsync(Act(PreviewActions.Script, "home.html", "location.href = 'https://example.org/'"), Ct);

        Assert.Equal("The frame home.html left its document while it was read, so nothing came back. The board shows the mockup's file again; read it again.", script.Refusal);
    }

    [Fact]
    public async Task A_frame_named_while_a_page_is_shown_is_refused()
    {
        (PreviewDesk desk, _) = Desk();
        _ = await desk.RunAsync(new PreviewRequestBody("r1", Session, PreviewActions.Open, Origin + "/index.html", Origin, Name: "index.html", TimeoutMs: 20_000, Key: "k3y"), Ct);

        PreviewAnswerBody answer = await desk.RunAsync(Act(PreviewActions.Text, "home.html"), Ct);

        Assert.Equal(PreviewWords.NoBoard, answer.Refusal);
    }

    [Fact]
    public async Task A_frames_script_error_is_its_own_marked_on_the_board_and_read_with_that_frame_alone()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(OpenBoard(), Ct);
        desk.Page.Logged(new PreviewLine("log", "home ready", "mockups/home.html:3", "home.html"));
        desk.Page.Logged(new PreviewLine("error", "Uncaught ReferenceError: start is not defined", "mockups/phone.html:12", "phone.html"));

        PreviewAnswerBody listed = await desk.RunAsync(Act(PreviewActions.Text), Ct);
        PreviewAnswerBody phone = await desk.RunAsync(Act(PreviewActions.Console, "phone.html"), Ct);
        PreviewAnswerBody again = await desk.RunAsync(Act(PreviewActions.Console, "phone.html"), Ct);
        PreviewAnswerBody all = await desk.RunAsync(Act(PreviewActions.Console), Ct);

        Assert.Contains("phone.html \"Phone\" 390x844, loaded, 1 console error", listed.Text, StringComparison.Ordinal);
        Assert.Contains("home.html \"Home\" 1280x800, loaded, no console errors", listed.Text, StringComparison.Ordinal);
        Assert.Equal("[error in phone.html] Uncaught ReferenceError: start is not defined (mockups/phone.html:12)", phone.Text);
        Assert.Equal("No console messages from phone.html since the last read.", again.Text);
        Assert.Equal("[log in home.html] home ready (mockups/home.html:3)", all.Text);
        Assert.Equal("""{"type":"marks","frames":[{"file":"phone.html","text":"1 script error"}]}""", browser.Posted[^1]);
    }

    [Fact]
    public async Task A_new_document_of_a_frame_clears_its_marks()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(OpenBoard(), Ct);
        desk.Page.Logged(new PreviewLine("error", "boom", null, "phone.html"));

        desk.Page.FrameLoading("phone.html");

        Assert.Equal("""{"type":"marks","frames":[]}""", browser.Posted[^1]);
    }

    [Fact]
    public async Task A_click_names_the_frames_file_for_the_message_of_the_boards_chat_and_a_click_on_the_empty_board_takes_it_out()
    {
        (PreviewDesk desk, _) = Desk();
        _ = await desk.RunAsync(OpenBoard(), Ct);
        var picked = new List<(string? Path, string Session)>();
        desk.Picked += (_, said) => picked.Add((said.Path, said.SessionId));

        // Where the frames lie and which is selected is not a pick: moving or resizing says nothing.
        desk.Said(ThreeFrames.Replace("\"selected\":null", "\"selected\":\"phone.html\"", StringComparison.Ordinal));
        List<(string?, string)> afterState = [.. picked];
        desk.Said("""{"type":"pick","file":"phone.html"}""");
        desk.Said("""{"type":"pick","file":"home.html"}""");
        desk.Said("""{"type":"pick","file":null}""");

        Assert.Empty(afterState);
        Assert.Equal([("mockups/phone.html", Session.ToString()), ("mockups/home.html", Session.ToString()), (null, Session.ToString())], picked);
    }

    [Fact]
    public async Task A_mockup_opens_at_full_size_and_the_board_comes_back_with_its_selection()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(OpenBoard(), Ct);
        desk.Said(ThreeFrames.Replace("\"selected\":null", "\"selected\":\"phone.html\"", StringComparison.Ordinal));

        desk.Said("""{"type":"open","file":"phone.html"}""");
        (bool board, bool back, string heading) = (desk.Page.IsBoard, desk.Page.CanGoBack, desk.Page.Heading);
        string? backed = await desk.BackToBoardAsync();

        Assert.Equal([new Uri(BoardAddress), new Uri(Origin + "/mockups/phone.html"), new Uri(BoardAddress)], browser.Loaded);
        Assert.Equal((false, true, "mockups/phone.html"), (board, back, heading));
        Assert.Null(backed);
        Assert.Equal((true, false, "mockups/"), (desk.Page.IsBoard, desk.Page.CanGoBack, desk.Page.Heading));
        Assert.Equal("""{"type":"select","file":"phone.html"}""", browser.Posted[^1]);
    }

    [Fact]
    public async Task The_panes_keys_ask_for_the_whole_window_and_end_a_frames_use_and_nothing_the_board_says_does()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(OpenBoard(), Ct);
        int asked = 0;
        desk.WideAsked += (_, _) => asked++;

        desk.Said("""{"type":"wide"}""");
        desk.KeyPressed(PreviewKeys.Wide);
        desk.KeyPressed(PreviewKeys.Escape);

        Assert.Equal(1, asked);
        Assert.Equal("""{"type":"command","name":"release"}""", browser.Posted[^1]);
    }

    [Fact]
    public async Task A_target_on_the_board_is_taken_when_it_names_the_board_or_the_mockup_open_at_full_size_and_refused_otherwise()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(OpenBoard(), Ct);

        PreviewAnswerBody bare = await desk.RunAsync(Act(PreviewActions.Text) with { Name = "mockups" }, Ct);
        PreviewAnswerBody slashed = await desk.RunAsync(Act(PreviewActions.Text) with { Name = "mockups/" }, Ct);
        PreviewAnswerBody mockup = await desk.RunAsync(Act(PreviewActions.Text, frame: "home.html") with { Name = "mockups/home.html" }, Ct);
        PreviewAnswerBody other = await desk.RunAsync(Act(PreviewActions.Reload) with { Name = "index.html" }, Ct);

        _ = await desk.OpenAtFullSizeAsync("home.html");
        PreviewAnswerBody full = await desk.RunAsync(Act(PreviewActions.Text) with { Name = "mockups/home.html" }, Ct);
        PreviewAnswerBody board = await desk.RunAsync(Act(PreviewActions.Script, code: "return 1") with { Name = "mockups/" }, Ct);

        Assert.Null(bare.Refusal);
        Assert.StartsWith("Board of mockups/: 3 mockups", bare.Text, StringComparison.Ordinal);
        Assert.Null(slashed.Refusal);
        Assert.Equal("The preview was opened on mockups/, not mockups/home.html, so nothing was done. Open mockups/home.html first with open, or leave target out to act on the page the preview shows.", mockup.Refusal);
        Assert.Equal("The preview was opened on mockups/, not index.html, so nothing was done. Open index.html first with open, or leave target out to act on the page the preview shows.", other.Refusal);
        Assert.Equal(0, browser.Reloads);
        Assert.Null(full.Refusal);
        Assert.Equal("The preview was opened on mockups/home.html, not mockups/, so nothing was done. Open mockups/ first with open, or leave target out to act on the page the preview shows.", board.Refusal);
        Assert.Empty(browser.Scripts);
    }

    [Fact]
    public async Task What_the_board_says_out_of_its_shapes_is_dropped()
    {
        (PreviewDesk desk, _) = Desk();
        _ = await desk.RunAsync(OpenBoard(), Ct);
        var picked = new List<string?>();
        desk.Picked += (_, said) => picked.Add(said.Path);

        desk.Said("""{"type":"pick","file":"../secret.html"}""");
        desk.Said("""{"type":"pick","file":"home.html","extra":1}""");
        desk.Said("""{"type":"pick"}""");
        desk.Said("""{"type":"mention","file":"home.html"}""");
        desk.Said("""{"type":"state","view":{"x":0,"y":0,"zoom":9},"selected":null,"frames":[]}""");
        desk.Said("not json");

        Assert.Empty(picked);
        Assert.Equal("50%", desk.Page.Zoom);
    }

    [Fact]
    public async Task The_layout_goes_to_the_host_once_a_gesture_has_ended_once_and_at_once_when_the_board_is_left()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 20, 0, 0, TimeSpan.Zero));
        (PreviewDesk desk, FakeBrowser browser) = Desk(time);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(PreviewMethods.Attach, new EmptyBody())
            .Answer(PreviewMethods.BoardSave, new EmptyBody()));
        desk.Use(host.Connection);
        _ = await desk.RunAsync(OpenBoard(), Ct);

        // The owner drags phone.html: the board says so at each step, and the layout goes once the steps stop.
        string moved = ThreeFrames.Replace("\"x\":1376", "\"x\":1500", StringComparison.Ordinal);
        desk.Said(moved);
        time.Advance(TimeSpan.FromMilliseconds(399));
        int early = host.Count(PreviewMethods.BoardSave);
        time.Advance(TimeSpan.FromMilliseconds(1));
        await host.UntilAsync(PreviewMethods.BoardSave, 1);
        desk.Said(moved);
        time.Advance(TimeSpan.FromSeconds(1));
        desk.Said(moved.Replace("\"zoom\":0.5", "\"zoom\":0.75", StringComparison.Ordinal));
        _ = await desk.OpenAtFullSizeAsync("home.html");
        await host.UntilAsync(PreviewMethods.BoardSave, 2);

        IReadOnlyList<PreviewBoardSaveBody> saves = host.Bodies<PreviewBoardSaveBody>(PreviewMethods.BoardSave);
        Assert.Equal(0, early);
        Assert.Equal(2, saves.Count);
        Assert.Equal(("mockups", 0.5), (saves[0].Folder, saves[0].Layout.View!.Zoom));
        Assert.Equal(1500, saves[0].Layout.Frames.Single(static frame => string.Equals(frame.File, "phone.html", StringComparison.Ordinal)).X);
        Assert.All(saves[0].Layout.Frames, static frame => Assert.Null(frame.Width));
        Assert.Equal(0.75, saves[1].Layout.View!.Zoom);
        Assert.Equal(new Uri(Origin + "/mockups/home.html"), browser.Loaded[^1]);
    }

    [Fact]
    public async Task The_owner_opens_the_board_without_a_model_and_the_offer_counts_the_mockups()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(PreviewMethods.Attach, new EmptyBody())
            .Answer<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, static asked => Task.FromResult(asked.Open
                ? new PreviewBoardResultBody("mockups", 3, BoardAddress, Origin, "k3y")
                : new PreviewBoardResultBody("mockups", 3))));
        desk.Use(host.Connection);

        await desk.RefreshOfferAsync(Session.ToString(), Ct);
        string? opened = await desk.OpenBoardAsync(Session.ToString(), Ct);

        Assert.Equal(3, desk.Mockups);
        Assert.Null(opened);
        Assert.Equal([new Uri(BoardAddress)], browser.Loaded);
        Assert.Equal(("mockups/", "k3y", true), (desk.Page.Heading, desk.Page.Key, desk.Page.IsBoard));
        Assert.Equal([false, true], host.Bodies<PreviewBoardBody>(PreviewMethods.Board).Select(static body => body.Open));
    }
}
