using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// The strip of tabs in the preview's header (2026-12-13; the owner: "in my preview panel I don't have any banners to switch between older
/// generated preview files. That is bad"), over a fake browser: the pages and the board a chat showed, in order, the shown one marked; the
/// same after the pane was closed and shown again, after another chat and back, and after a restart, rebuilt from the chat's turns and the
/// small file of titles and closed tabs; a closed tab stays closed until a later turn opens its page; a page whose file is gone says the
/// server's words; and the model's next action after the owner turned the pane to another tab acts on the model's own page, loaded again
/// and said so.
/// </summary>
public sealed class PreviewTabsTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private static readonly SessionId Other = SessionId.Parse("ses_0000000000000000000000000000000b");
    private const string Origin = "http://127.0.0.1:50123";
    private static readonly string Folder = BoardLayouts.MockupsFolderOf(Session);
    private static readonly string Board = Origin + "/" + Folder + "/";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PreviewRequestBody Open(string id, string path, SessionId? session = null) =>
        new(id, session ?? Session, PreviewActions.Open, Origin + "/" + path, Origin, Name: path, TimeoutMs: 20_000, Key: "k3y");

    private static PreviewRequestBody Mockup(string id) =>
        new(id, Session, PreviewActions.Mockup, Board, Origin, Name: PreviewActions.MockupsTarget, TimeoutMs: 20_000, Key: "k3y", Board: Folder, Frame: "home.html", Version: 1);

    private static PreviewRequestBody Text(string id) => new(id, Session, PreviewActions.Text, TimeoutMs: 10_000);

    private const string HomeLoaded = """{"type":"state","view":{"x":0,"y":0,"zoom":0.5},"selected":null,"frames":[{"file":"home.html","x":0,"y":0,"width":960,"height":600,"sized":false,"title":"Home","loaded":true,"version":1,"versions":1}]}""";

    private static (PreviewDesk Desk, FakeBrowser Browser) Desk(PreviewTabMemory? memory = null)
    {
        var desk = new PreviewDesk(new InlineUi());
        var browser = new FakeBrowser();
        desk.Show(browser);
        desk.Tabs.Keep(memory ?? PreviewTabMemory.InMemory());
        browser.Loading = address =>
        {
            if (string.Equals(address.AbsoluteUri, Board, StringComparison.Ordinal))
            {
                desk.Said("{\"type\":\"ready\",\"folder\":\"" + Folder + "\"}");
                desk.Said(HomeLoaded);
            }
        };
        return (desk, browser);
    }

    /// <summary>The model opens site/index.html, then about.html, then shows a mockup; the pages say their titles as they load.</summary>
    private static async Task ShowThreeAsync(PreviewDesk desk)
    {
        Assert.Null((await desk.RunAsync(Open("r1", "site/index.html"), Ct)).Refusal);
        desk.Page.Titled("Northwind — home");
        Assert.Null((await desk.RunAsync(Open("r2", "about.html"), Ct)).Refusal);
        desk.Page.Titled("About us");
        Assert.Null((await desk.RunAsync(Mockup("r3"), Ct)).Refusal);
    }

    private static string[] Keys(PreviewDesk desk) => [.. desk.Tabs.Items.Select(static tab => tab.Key)];

    private static string? Marked(PreviewDesk desk) => desk.Tabs.Items.SingleOrDefault(static tab => tab.IsCurrent)?.Key;

    /// <summary>The chat's turns as the Host would read them: one turn per call, each done.</summary>
    internal static TurnItem[] Turns(params (long Seq, string Tool, string Arguments)[] calls) =>
        [.. calls.Select(static call =>
        {
            string turn = "trn_" + call.Seq.ToString("D32", System.Globalization.CultureInfo.InvariantCulture);
            var answer = new AnswerItem(turn, 1, string.Empty, false, string.Empty, false, [call.Tool], 0, 0, [new ToolCallItem(turn, "c1", call.Tool, string.Empty, call.Arguments, "done", null)]);
            return new TurnItem(turn, call.Seq, "Go on.", false, [answer], null, call.Seq + 1);
        })];

    private static readonly TurnItem[] ThreeTurns = Turns(
        (10, "preview", """{"action":"open","target":"site/index.html"}"""),
        (20, "preview", """{"action":"open","target":"about.html"}"""),
        (30, "mockup", """{"name":"home","html":"<h1>Home</h1>"}"""));

    [Fact]
    public async Task After_two_pages_and_a_mockup_the_strip_holds_the_board_then_the_pages_with_the_board_marked()
    {
        (PreviewDesk desk, _) = Desk();
        Assert.False(desk.Tabs.HasStrip);

        await ShowThreeAsync(desk);

        Assert.Equal([PreviewTabOpens.MockupsKey, "site/index.html", "about.html"], Keys(desk));
        Assert.Equal(["Mockups", "Northwind — home", "About us"], desk.Tabs.Items.Select(static tab => tab.Title), StringComparer.Ordinal);
        Assert.Equal((1, "1"), (desk.Tabs.Items[0].Count, desk.Tabs.Items[0].CountText));
        Assert.Equal(PreviewTabOpens.MockupsKey, Marked(desk));
        Assert.True(desk.Tabs.HasStrip);
        Assert.Equal(("site/index.html", "preview.tab.site/index.html", "preview.tab.mockups"), (desk.Tabs.Items[1].Path, desk.Tabs.Items[1].AutomationId, desk.Tabs.Items[0].AutomationId));
    }

    [Fact]
    public async Task One_page_alone_draws_no_strip_and_the_header_keeps_its_title()
    {
        (PreviewDesk desk, _) = Desk();
        Assert.Null((await desk.RunAsync(Open("r1", "site/index.html"), Ct)).Refusal);

        Assert.Equal(["site/index.html"], Keys(desk));
        Assert.False(desk.Tabs.HasStrip);
    }

    [Fact]
    public async Task The_strip_is_the_same_after_the_pane_was_closed_and_after_another_chat_and_back()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        desk.Select(Session.ToString());
        await ShowThreeAsync(desk);

        // Closed: the strip waits; nothing is marked while the pane shows nothing.
        desk.Closed();
        Assert.Equal([PreviewTabOpens.MockupsKey, "site/index.html", "about.html"], Keys(desk));
        Assert.Null(Marked(desk));
        Assert.Null(await desk.ShowAgainAsync(Ct));
        Assert.Equal([PreviewTabOpens.MockupsKey, "site/index.html", "about.html"], Keys(desk));
        Assert.Equal(PreviewTabOpens.MockupsKey, Marked(desk));

        // Another chat's page: its own strip, one page and so no strip drawn.
        Assert.Null((await desk.RunAsync(Open("o1", "index.html", Other), Ct)).Refusal);
        Assert.Equal(["index.html"], Keys(desk));
        Assert.False(desk.Tabs.HasStrip);

        // Back: the same three, titles and all.
        desk.Select(Session.ToString());
        Assert.Null(await desk.ShowAgainAsync(Ct));
        Assert.Equal(["Mockups", "Northwind — home", "About us"], desk.Tabs.Items.Select(static tab => tab.Title), StringComparer.Ordinal);
        Assert.Equal(PreviewTabOpens.MockupsKey, Marked(desk));
        Assert.Equal(new Uri(Board), browser.Loaded[^1]);
    }

    [Fact]
    public async Task After_a_restart_the_strip_is_rebuilt_from_the_chats_turns_and_the_kept_titles_and_a_tab_opens_its_page()
    {
        string file = Path.Combine(Path.GetTempPath(), "ag1-tabs-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)), "preview-tabs.json");
        try
        {
            (PreviewDesk before, _) = Desk(PreviewTabMemory.Load(file));
            await ShowThreeAsync(before);
            before.Tabs.Read(Session.ToString(), ThreeTurns);

            // A new run: nothing shown yet; the conversation reads the chat's turns; the owner shows a mockup from its card.
            (PreviewDesk after, FakeBrowser browser) = Desk(PreviewTabMemory.Load(file));
            await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
                .Answer(PreviewMethods.Attach, new EmptyBody())
                .Answer<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, static _ => Task.FromResult(new PreviewBoardResultBody(Folder, 1, Board, Origin, "n3w"))));
            after.Use(host.Connection);
            after.Tabs.Read(Session.ToString(), ThreeTurns);
            Assert.Null(await after.Mockup.ShowAsync(Session.ToString(), "home", 1, Ct));

            Assert.Equal([PreviewTabOpens.MockupsKey, "site/index.html", "about.html"], Keys(after));
            Assert.Equal(["Mockups", "Northwind — home", "About us"], after.Tabs.Items.Select(static tab => tab.Title), StringComparer.Ordinal);
            Assert.Equal(PreviewTabOpens.MockupsKey, Marked(after));

            // A page's tab opens the file at the chat's file server, with its key, under the pane's rules.
            Assert.Null(await after.Tabs.OpenAsync(after.Tabs.Items[1], Ct));
            Assert.Equal(new Uri(Origin + "/site/index.html"), browser.Loaded[^1]);
            Assert.Equal(("site/index.html", "n3w", "site/index.html"), (after.Page.Name, after.Page.Key, Marked(after)));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    [Fact]
    public async Task A_closed_tab_leaves_the_strip_only_and_comes_back_when_a_later_turn_opens_its_page()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        await ShowThreeAsync(desk);
        desk.Tabs.Read(Session.ToString(), ThreeTurns);

        // A tab that is not shown: it goes, and the pane stays where it was.
        await desk.Tabs.CloseAsync(desk.Tabs.Items[1], Ct);
        Assert.Equal([PreviewTabOpens.MockupsKey, "about.html"], Keys(desk));
        Assert.Equal(PreviewTabOpens.MockupsKey, Marked(desk));
        desk.Tabs.Read(Session.ToString(), ThreeTurns);
        Assert.Equal([PreviewTabOpens.MockupsKey, "about.html"], Keys(desk));

        // The shown tab: its neighbour is shown.
        int loads = browser.Loaded.Count;
        await desk.Tabs.CloseAsync(desk.Tabs.Items[0], Ct);
        Assert.Equal(["about.html"], Keys(desk));
        Assert.Equal((loads + 1, new Uri(Origin + "/about.html"), "about.html"), (browser.Loaded.Count, browser.Loaded[^1], Marked(desk)));
        Assert.False(desk.Tabs.HasStrip);

        // A later turn opens site/index.html again: its tab is back, in its place.
        desk.Tabs.Read(Session.ToString(), [.. ThreeTurns, .. Turns((40, "preview", """{"action":"open","target":"site/index.html"}"""))]);
        Assert.Equal(["site/index.html", "about.html"], Keys(desk));
    }

    [Fact]
    public async Task A_page_whose_file_is_gone_says_the_servers_words_and_its_tab_can_be_closed()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        await ShowThreeAsync(desk);

        browser.LoadFails = "the file server answered 404";
        string? why = await desk.Tabs.OpenAsync(desk.Tabs.Items[2], Ct);

        Assert.Equal(PreviewWords.NotLoaded("the file server answered 404"), why);
        Assert.Equal((why, "about.html"), (desk.Page.Notice, Marked(desk)));
        browser.LoadFails = null;
        await desk.Tabs.CloseAsync(desk.Tabs.Items[2], Ct);
        Assert.DoesNotContain("about.html", Keys(desk), StringComparer.Ordinal);
    }

    [Fact]
    public async Task After_the_owner_turned_to_another_tab_the_models_next_action_loads_its_own_page_again_and_says_so()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        Assert.Null((await desk.RunAsync(Open("r1", "about.html"), Ct)).Refusal);
        Assert.Null((await desk.RunAsync(Open("r2", "site/index.html"), Ct)).Refusal);

        // Without a switch, nothing is loaded and nothing is said.
        PreviewAnswerBody plain = await desk.RunAsync(Text("r3"), Ct);
        Assert.DoesNotContain("note:", plain.Text, StringComparison.Ordinal);
        Assert.Equal(2, browser.Loaded.Count);

        // The owner turns the pane to about.html, during the turn or between its actions: the owner's act, nothing for the model yet.
        Assert.Null(await desk.Tabs.OpenAsync(desk.Tabs.Items.Single(static tab => string.Equals(tab.Key, "about.html", StringComparison.Ordinal)), Ct));
        Assert.Equal(("about.html", new Uri(Origin + "/about.html")), (desk.Page.Name, browser.Loaded[^1]));

        // The model's next action acts on site/index.html, loaded again first, and its answer says so before anything else.
        PreviewAnswerBody next = await desk.RunAsync(Text("r4"), Ct);
        Assert.Null(next.Refusal);
        Assert.StartsWith(PreviewTabs.SwitchedNote("site/index.html") + "\n", next.Text, StringComparison.Ordinal);
        Assert.Equal(("site/index.html", new Uri(Origin + "/site/index.html"), "site/index.html"), (desk.Page.Name, browser.Loaded[^1], Marked(desk)));
        Assert.Equal(
            "note: the owner had turned the preview to another page; site/index.html was loaded again before this action, so what was on it before (clicks, typed text, script state) is gone.",
            PreviewTabs.SwitchedNote("site/index.html"));

        // Once back on its page, the next action is plain again; a refusal carries the note too.
        Assert.DoesNotContain("note:", (await desk.RunAsync(Text("r5"), Ct)).Text, StringComparison.Ordinal);
        Assert.Null(await desk.Tabs.OpenAsync(desk.Tabs.Items.Single(static tab => string.Equals(tab.Key, "about.html", StringComparison.Ordinal)), Ct));
        PreviewAnswerBody refused = await desk.RunAsync(new PreviewRequestBody("r6", Session, PreviewActions.Text, TimeoutMs: 10_000, Frame: "home.html"), Ct);
        Assert.StartsWith(PreviewTabs.SwitchedNote("site/index.html") + "\n" + PreviewWords.NoBoard, refused.Refusal, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_models_board_of_mockups_is_shown_again_after_the_owner_turned_to_a_page()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        await ShowThreeAsync(desk);

        Assert.Null(await desk.Tabs.OpenAsync(desk.Tabs.Items[1], Ct));
        PreviewAnswerBody next = await desk.RunAsync(new PreviewRequestBody("r4", Session, PreviewActions.Text, TimeoutMs: 10_000), Ct);

        Assert.StartsWith(PreviewTabs.SwitchedNote("the mockup board") + "\n", next.Text, StringComparison.Ordinal);
        Assert.Equal((new Uri(Board), true), (browser.Loaded[^1], desk.Page.IsBoard));
    }

    [Fact]
    public async Task A_title_with_markup_and_control_characters_is_shown_as_plain_text_on_one_line()
    {
        (PreviewDesk desk, _) = Desk();
        await ShowThreeAsync(desk);
        Assert.Null(await desk.Tabs.OpenAsync(desk.Tabs.Items[2], Ct));

        desk.Page.Titled("<b>About</b>\r\n\t<script>x()</script>\u0007\u202Eus");

        Assert.Equal("<b>About</b> <script>x()</script> us", desk.Tabs.Items[2].Title);
    }
}
