using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Preview;
using Ag1.Domain.Primitives;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// The desktop's side of the preview (design spec P9.0, plan revision 167), over a fake browser: an open loads the address the Host gave
/// and answers with the page's text and how its console stands; reads before a page, of another chat's page, or after the user closed it
/// are refused in one plain sentence; a script's value comes back and what it threw is a failure; the console and the requests are read
/// once; a navigation away is cancelled, said in one line and handed to the Host to journal; and the user's own change is what the next
/// read sees.
/// </summary>
public sealed class PreviewDeskTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private static readonly SessionId Other = SessionId.Parse("ses_0000000000000000000000000000000b");
    private const string Origin = "http://127.0.0.1:50123";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (PreviewDesk Desk, FakeBrowser Browser) Desk(TimeProvider? time = null)
    {
        var desk = new PreviewDesk(new InlineUi(), time);
        var browser = new FakeBrowser();
        desk.Show(browser);
        return (desk, browser);
    }

    private static PreviewRequestBody Open(SessionId? session = null) =>
        new("r1", session ?? Session, PreviewActions.Open, Origin + "/index.html", Origin, Name: "index.html", TimeoutMs: 20_000, Key: "k3y");

    private static PreviewRequestBody Read(string action, SessionId? session = null, string? code = null) => new("r2", session ?? Session, action, Code: code, TimeoutMs: 10_000);

    [Fact]
    public async Task An_open_loads_the_hosts_address_and_answers_with_the_pages_text_and_its_console()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        desk.Page.Logged(new PreviewLine("log", "from an earlier page"));

        PreviewAnswerBody answer = await desk.RunAsync(Open(), Ct);
        desk.Page.Logged(new PreviewLine("error", "Uncaught ReferenceError: rest is not defined", "game.js:12"));
        PreviewAnswerBody again = await desk.RunAsync(Read(PreviewActions.Reload), Ct);

        Assert.Equal([new Uri(Origin + "/index.html")], browser.Loaded);
        Assert.Null(answer.Refusal);
        Assert.Equal(Origin, answer.Origin);
        Assert.StartsWith("Opened index.html. The console has no errors or warnings.", answer.Text, StringComparison.Ordinal);
        Assert.Contains("Title: Game", answer.Text, StringComparison.Ordinal);
        Assert.Contains("Press Enter to start", answer.Text, StringComparison.Ordinal);
        Assert.StartsWith("Reloaded index.html. The console has 1 error and 0 warnings; read them with console.", again.Text, StringComparison.Ordinal);
        Assert.Equal(1, browser.Reloads);
        Assert.Equal(("k3y", Session.ToString(), true, "index.html"), (desk.Page.Key, desk.Page.SessionId, desk.Page.IsOpen, desk.Page.Heading));
    }

    [Fact]
    public async Task A_page_that_does_not_load_is_a_failure_in_words()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        browser.LoadFails = "the file server answered 404";

        PreviewAnswerBody answer = await desk.RunAsync(Open(), Ct);

        Assert.Equal("The page did not load: the file server answered 404", answer.Refusal);
    }

    [Fact]
    public async Task Reads_before_a_page_of_another_chats_page_or_after_the_user_closed_it_are_refused_in_one_sentence()
    {
        (PreviewDesk desk, _) = Desk();

        PreviewAnswerBody before = await desk.RunAsync(Read(PreviewActions.Text), Ct);
        _ = await desk.RunAsync(Open(), Ct);
        PreviewAnswerBody other = await desk.RunAsync(Read(PreviewActions.Console, Other), Ct);
        desk.Page.Close();
        PreviewAnswerBody closed = await desk.RunAsync(Read(PreviewActions.Text), Ct);
        PreviewAnswerBody reopened = await desk.RunAsync(Open(), Ct);

        Assert.Equal(PreviewWords.NothingOpen, before.Refusal);
        Assert.Equal(PreviewWords.OtherChat, other.Refusal);
        Assert.Equal(PreviewWords.Closed, closed.Refusal);
        Assert.Null(reopened.Refusal);
        Assert.True(desk.Page.IsOpen);
    }

    [Fact]
    public async Task Without_a_pane_every_action_is_refused()
    {
        var desk = new PreviewDesk(new InlineUi());

        PreviewAnswerBody answer = await desk.RunAsync(Open(), Ct);

        Assert.Equal(PreviewWords.NoPane, answer.Refusal);
    }

    [Fact]
    public async Task A_scripts_value_comes_back_and_what_it_threw_is_a_failure()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(Open(), Ct);
        browser.Evaluate = static expression => expression.Contains("state", StringComparison.Ordinal)
            ? """{"result":{"type":"object","value":{"state":"playing","score":0}}}"""
            : expression.Contains("title", StringComparison.Ordinal)
                ? """{"result":{"type":"string","value":"Game"}}"""
                : """{"result":{"type":"object","className":"ReferenceError"},"exceptionDetails":{"text":"Uncaught","exception":{"description":"ReferenceError: reset is not defined\n    at <anonymous>:2:1"}}}""";

        PreviewAnswerBody state = await desk.RunAsync(Read(PreviewActions.Script, code: "return { state: game.state, score: game.score }"), Ct);
        PreviewAnswerBody title = await desk.RunAsync(Read(PreviewActions.Script, code: "document.title"), Ct);
        PreviewAnswerBody thrown = await desk.RunAsync(Read(PreviewActions.Script, code: "reset()"), Ct);

        Assert.Equal("""{"state":"playing","score":0}""", state.Text);
        Assert.Equal("Game", title.Text);
        Assert.StartsWith("The script threw: ReferenceError: reset is not defined", thrown.Refusal, StringComparison.Ordinal);
        Assert.Equal(PreviewScripts.Script("document.title"), browser.Scripts[1]);
    }

    /// <summary>
    /// The page's own parser decides whether the code is one expression (2026-12-10): it is compiled as one first and as a function body
    /// only when that does not parse, and it is passed as a string, so the code is never read as part of the wrapper. That the wrapper
    /// returns an expression's value, a body's return, and runs each once was checked in a JavaScript engine (Node 22).
    /// </summary>
    [Theory]
    [InlineData("document.title", "\"document.title\"")]
    [InlineData("  document.title ;; ", "\"document.title\"")]
    [InlineData("document.returnValue", "\"document.returnValue\"")]
    [InlineData("'); alert(1); ('", "\"\\u0027); alert(1); (\\u0027\"")]
    public void A_script_is_compiled_as_one_expression_first_and_as_a_body_only_when_it_is_none(string code, string literal)
    {
        string wrapped = PreviewScripts.Script(code);

        Assert.Contains("try { run = new AsyncFunction('return (\\n' + " + literal + " + '\\n);'); }", wrapped, StringComparison.Ordinal);
        Assert.Contains("catch (e) { if (!(e instanceof SyntaxError)) throw e; run = new AsyncFunction(" + PreviewScripts.Literal(code) + "); }", wrapped, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(wrapped, @"run\(\)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
    }

    private sealed class StalledUi : IUiDispatcher
    {
        private readonly Queue<Action> _posts = new();

        public void Post(Action action) => _posts.Enqueue(action);

        public void Flush()
        {
            while (_posts.TryDequeue(out Action? action))
            {
                action();
            }
        }
    }

    [Fact]
    public async Task A_request_stuck_in_the_dispatch_queue_expires_without_late_navigation()
    {
        var ui = new StalledUi();
        var time = new FakeTimeProvider();
        var desk = new PreviewDesk(ui, time);
        var browser = new FakeBrowser();
        desk.Show(browser);
        var runner = new PreviewRunner(desk, new PreviewIdle(desk, ui, time), ui, time);
        Task<PreviewAnswerBody> waiting = runner.DispatchAsync(Open() with { TimeoutMs = 1_000 });
        Assert.False(waiting.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("The preview did not finish in time.", (await waiting.WaitAsync(Ct)).Refusal);
        ui.Flush();
        Assert.Empty(browser.Loaded);
        Assert.False(desk.Page.IsOpen);
    }

    [Fact]
    public async Task A_browser_evaluation_that_ignores_cancellation_still_returns_the_preview_timeout()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 18, 0, 0, TimeSpan.Zero));
        (PreviewDesk desk, FakeBrowser browser) = Desk(time);
        _ = await desk.RunAsync(Open(), Ct);
        browser.PendingEvaluation = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var answered = new TaskCompletionSource<PreviewAnswerBody>(TaskCreationOptions.RunContinuationsAsynchronously);

        Task running = desk.RunIntoAsync(Read(PreviewActions.Script, code: "while (true) {}") with { TimeoutMs = 1_000 }, answered, Ct);
        time.Advance(TimeSpan.FromSeconds(1));
        await running;

        PreviewAnswerBody result = await answered.Task;
        Assert.Equal("The preview did not finish in time.", result.Refusal);
        Assert.False(browser.PendingEvaluation.Task.IsCompleted);
    }

    [Fact]
    public async Task The_console_and_the_requests_are_read_once_and_a_refused_request_says_why_and_goes_to_the_host_once()
    {
        (PreviewDesk desk, _) = Desk();
        _ = await desk.RunAsync(Open(), Ct);
        desk.Page.Logged(new PreviewLine("error", "Uncaught TypeError: x is null", "game.js:3"));
        desk.Page.Answered("GET", Origin + "/game.js", 200);
        desk.Page.Refused(new PreviewBlockedBody("GET", "http://192.168.1.10/api", PreviewReasons.PrivateAddress, "192.168.1.10"));

        PreviewAnswerBody console = await desk.RunAsync(Read(PreviewActions.Console), Ct);
        PreviewAnswerBody requests = await desk.RunAsync(Read(PreviewActions.Requests), Ct);
        PreviewAnswerBody again = await desk.RunAsync(Read(PreviewActions.Console), Ct);
        PreviewAnswerBody none = await desk.RunAsync(Read(PreviewActions.Requests), Ct);

        Assert.Equal("[error] Uncaught TypeError: x is null (game.js:3)", console.Text);
        Assert.Equal(
            "[GET 200] http://127.0.0.1:50123/game.js\n[GET refused] http://192.168.1.10/api (192.168.1.10 is on this computer or its network)",
            requests.Text!.ReplaceLineEndings("\n"));
        Assert.Equal("No console messages since the last read.", again.Text);
        Assert.Equal("No requests since the last read.", none.Text);
        Assert.Equal([new PreviewBlockedBody("GET", "http://192.168.1.10/api", PreviewReasons.PrivateAddress, "192.168.1.10")], console.Blocked!);
        Assert.Empty(requests.Blocked!);
    }

    [Fact]
    public async Task A_navigation_away_stays_on_the_page_is_said_in_one_line_and_is_handed_to_the_host()
    {
        (PreviewDesk desk, _) = Desk();
        _ = await desk.RunAsync(Open(), Ct);

        desk.Page.NavigationRefused("https://example.org/login");
        PreviewAnswerBody console = await desk.RunAsync(Read(PreviewActions.Console), Ct);

        Assert.Equal("The page tried to open example.org. The preview shows only this folder's files, so it stayed here.", desk.Page.Notice);
        Assert.Contains("[preview] The page tried to open example.org.", console.Text, StringComparison.Ordinal);
        Assert.Equal([new PreviewBlockedBody("GET", "https://example.org/login", PreviewReasons.NavigationAway)], console.Blocked!);
    }

    [Fact]
    public async Task What_the_user_changed_in_the_page_is_what_the_next_read_sees()
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(Open(), Ct);
        PreviewAnswerBody before = await desk.RunAsync(Read(PreviewActions.Text), Ct);

        // The user pressed Enter in the pane: nothing is recorded of it, and the page shows what it shows now.
        browser.Facts = """{"title":"Game","url":"http://127.0.0.1:50123/index.html","text":"Score 0","cut":0,"canvases":[{"id":"board","width":320,"height":240,"shownWidth":320,"shownHeight":240,"colours":[["#000000",88],["#f0f0f0",12]],"box":[40,20,280,220]}]}""";
        PreviewAnswerBody after = await desk.RunAsync(Read(PreviewActions.Text), Ct);

        Assert.Contains("Press Enter to start", before.Text, StringComparison.Ordinal);
        Assert.Contains("Score 0", after.Text, StringComparison.Ordinal);
        Assert.Contains("Canvas #board 320x240, shown 320x240; colours #000000 88%, #f0f0f0 12%; drawing fills 40,20 to 280,220", after.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("index.html")]
    [InlineData("/index.html")]
    [InlineData("INDEX.html")]
    public async Task A_target_that_names_the_open_page_acts_on_it(string named)
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(Open(), Ct);

        PreviewAnswerBody text = await desk.RunAsync(Read(PreviewActions.Text) with { Name = named }, Ct);
        PreviewAnswerBody reloaded = await desk.RunAsync(Read(PreviewActions.Reload) with { Name = named }, Ct);

        Assert.Null(text.Refusal);
        Assert.Contains("Press Enter to start", text.Text, StringComparison.Ordinal);
        Assert.Null(reloaded.Refusal);
        Assert.Equal(1, browser.Reloads);
    }

    [Theory]
    [InlineData(PreviewActions.Text)]
    [InlineData(PreviewActions.Tree)]
    [InlineData(PreviewActions.Reload)]
    [InlineData(PreviewActions.Script)]
    [InlineData(PreviewActions.Picture)]
    [InlineData(PreviewActions.Console)]
    public async Task A_target_that_names_another_page_is_refused_naming_the_open_one_and_nothing_is_run(string action)
    {
        (PreviewDesk desk, FakeBrowser browser) = Desk();
        _ = await desk.RunAsync(Open(), Ct);
        int evaluations = browser.Evaluations;
        desk.Page.Logged(new PreviewLine("log", "kept for the next read"));

        PreviewAnswerBody answer = await desk.RunAsync(Read(action, code: action is PreviewActions.Script ? "return 1" : null) with { Name = "about.html" }, Ct);
        PreviewAnswerBody console = await desk.RunAsync(Read(PreviewActions.Console), Ct);

        Assert.Equal("The preview was opened on index.html, not about.html, so nothing was done. Open about.html first with open, or leave target out to act on the page the preview shows.", answer.Refusal);
        Assert.Null(answer.Text);
        Assert.Equal((0, evaluations, 0, 0), (browser.Reloads, browser.Evaluations, browser.Scripts.Count, browser.DevTools.Count));
        Assert.Contains("kept for the next read", console.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_devtools_events_become_console_lines()
    {
        PreviewLine? logged = PreviewDevTools.Line(PreviewDevTools.ConsoleCalled, """{"type":"warning","args":[{"type":"string","value":"slow frame"},{"type":"number","value":42}],"stackTrace":{"callFrames":[{"url":"http://127.0.0.1:50123/js/game.js","lineNumber":9}]}}""");
        PreviewLine? thrown = PreviewDevTools.Line(PreviewDevTools.ExceptionThrown, """{"timestamp":1,"exceptionDetails":{"text":"Uncaught","lineNumber":0,"url":"http://127.0.0.1:50123/index.html","exception":{"description":"TypeError: Cannot read properties of null"}}}""");
        PreviewLine? browser = PreviewDevTools.Line(PreviewDevTools.LogEntry, """{"entry":{"source":"network","level":"error","text":"Failed to load resource: 404","url":"http://127.0.0.1:50123/missing.png"}}""");

        Assert.Equal(new PreviewLine("warn", "slow frame 42", "js/game.js:10"), logged);
        Assert.Equal(new PreviewLine("error", "TypeError: Cannot read properties of null", "index.html:1"), thrown);
        Assert.Equal(new PreviewLine("error", "Failed to load resource: 404", "missing.png"), browser);
        Assert.Null(PreviewDevTools.Line("Runtime.executionContextCreated", "{}"));
    }

    [Fact]
    public void A_site_question_is_asked_in_the_previews_own_words()
    {
        var asked = new ApprovalRequestedBody(
            ApprovalId.Parse("apr_0000000000000000000000000000000a"),
            Sha256Digest.Compute("x"u8),
            "preview",
            ToolEffect.Network,
            [new ApprovalFieldBody("Site", "https://cdn.example.org")],
            [AskReason.NewNetworkOrigin],
            new DateTimeOffset(2026, 12, 4, 23, 0, 0, TimeSpan.Zero),
            Tainted: false,
            ApprovalSubjects.Operation);

        Assert.Equal("Let the preview load from this site?", ApprovalWords.Question("preview"));
        Assert.Equal(("Allow", string.Empty, "Don't allow"), ApprovalWords.Answers(asked));
        Assert.Equal("Covers this site, for the pages of the preview", ApprovalWords.Covers("preview"));
        Assert.StartsWith("Lets the page in the preview load scripts, styles, pictures and fonts from this site.", ApprovalWords.Sentence(asked), StringComparison.Ordinal);
    }
}
