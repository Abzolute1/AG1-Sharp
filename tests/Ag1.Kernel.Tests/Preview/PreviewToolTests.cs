using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Preview;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Preview;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Preview;

/// <summary>
/// <c>preview</c> in a session (design spec P9.0, P9.3 rules 1, 6 and 7; plan revision 167): offered only while a desktop pane shows
/// previews; a read in every level, run unasked; what the page says comes back enveloped as the tool's and taints the session under the
/// page's origin as a fetched page does; each request of the page the pane refused is journaled in the operation, closed by
/// <c>egress.denied</c>; a pane that went away is a plain failure the model can read; and only a file of the folder is opened.
/// </summary>
public sealed class PreviewToolTests
{
    private const string Origin = "http://127.0.0.1:50123";
    private const string Open = """{"action":"open","target":"index.html"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(KernelBench Bench, ScriptedPreview Preview)> BenchAsync(params IReadOnlyList<ModelEvent>[] responses)
    {
        KernelBench bench = await KernelBench.CreateAsync(responses);
        var preview = new ScriptedPreview();
        bench.Preview = preview;
        return (bench, preview);
    }

    [Fact]
    public async Task Without_a_desktop_pane_the_session_is_not_offered_preview_and_a_call_is_an_unknown_tool()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "preview", Open)), ModelScript.Say("Done."));
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("look at it", Ct);

        Assert.DoesNotContain(bench.Model.Requests[0].Tools, static tool => tool.Name is "preview");
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(result.IsError);
        Assert.Contains("'preview' is not a tool", result.Content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SessionMode.Interactive)]
    [InlineData(SessionMode.Standard)]
    [InlineData(SessionMode.FullAccess)]
    [InlineData(SessionMode.ReadOnly)]
    public async Task With_a_pane_an_open_runs_unasked_in_every_level_its_text_enveloped_and_the_session_tainted_by_the_page(SessionMode mode)
    {
        (KernelBench bench, ScriptedPreview preview) = await BenchAsync(ModelScript.Call(("c1", "preview", Open)), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        await bench.SetModeAsync(mode);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("look at it", Ct);

        Assert.Contains(bench.Model.Requests[0].Tools, static tool => tool.Name is "preview");
        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal(new PreviewOrder("open", "index.html"), Assert.Single(preview.Orders));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId operation = Assert.Single(events.OfType<OpStarted>()).OperationId;
        Assert.Equal(new SessionTainted("web:" + Origin, operation), Assert.Single(events.OfType<SessionTainted>()));
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.False(result.IsError);
        Assert.StartsWith("<untrusted source=\"tool:preview\"", result.Content, StringComparison.Ordinal);
        Assert.Contains("Hello", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_request_the_pane_refused_is_journaled_in_the_operation_closed_by_its_denial_with_its_reason_and_address()
    {
        (KernelBench bench, ScriptedPreview preview) = await BenchAsync(ModelScript.Call(("c1", "preview", """{"action":"console"}""")), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        preview.Answer = static _ => new PreviewAnswer("[error] Failed to load http://192.168.1.10/api", Origin,
        [
            new PreviewBlocked("GET", "http://192.168.1.10/api", PreviewReasons.PrivateAddress, "192.168.1.10"),
            new PreviewBlocked("PUT", "https://cdn.example.org/x.js", PreviewReasons.SiteRefused),
            new PreviewBlocked("GET", "not an address", PreviewReasons.SiteRefused),
            new PreviewBlocked("GET", "https://cdn.example.org/y.js", "SomethingElse"),
        ]);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("read the console", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId operation = Assert.Single(events.OfType<OpStarted>()).OperationId;
        EgressRequested[] requested = [.. events.OfType<EgressRequested>()];
        Assert.Equal(
            [(operation, 1, "GET", "http://192.168.1.10"), (operation, 2, "POST", "https://cdn.example.org")],
            requested.Select(static one => (one.OperationId, one.RequestSeq, one.Method, one.Origin)));
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes("http://192.168.1.10/api")), requested[0].UrlSha256);
        Assert.Equal(
            [new EgressDenied(operation, 1, PreviewReasons.PrivateAddress, "192.168.1.10"), new EgressDenied(operation, 2, PreviewReasons.SiteRefused)],
            events.OfType<EgressDenied>());
        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        int succeeded = types.ToList().IndexOf(EventTypes.OpSucceeded);
        Assert.True(types.ToList().LastIndexOf(EventTypes.EgressDenied) < succeeded);
    }

    [Fact]
    public async Task A_pane_that_went_away_is_a_plain_failure_and_the_turn_goes_on()
    {
        (KernelBench bench, ScriptedPreview preview) = await BenchAsync(ModelScript.Call(("c1", "preview", """{"action":"text"}""")), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        preview.Answer = static _ => throw new ToolException(ErrorCodes.PreviewUnavailable, PreviewCalls.NoDesktop);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult outcome = await session.PromptAsync("read it", Ct);

        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(result.IsError);
        Assert.Contains("needs the AG1 Sharp desktop app", result.Content, StringComparison.Ordinal);
        Assert.Equal(TurnOutcome.EndTurn, outcome.Outcome);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<SessionTainted>());
    }

    [Fact]
    public async Task A_folder_opens_as_a_board_and_a_frame_reaches_the_pane_with_the_action_on_it()
    {
        (KernelBench bench, ScriptedPreview preview) = await BenchAsync(
            ModelScript.Call(("c1", "preview", """{"action":"open","target":"mockups/"}""")),
            ModelScript.Call(("c2", "preview", """{"action":"text","frame":"home.html"}""")),
            ModelScript.Call(("c3", "preview", """{"action":"script","frame":"phone.html","code":"return document.title"}""")),
            ModelScript.Call(("c4", "preview", """{"action":"console","frame":"phone.html"}""")),
            ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("show me the mockups", Ct);

        Assert.Equal(
            [
                new PreviewOrder("open", "mockups/"),
                new PreviewOrder("text", Frame: "home.html"),
                new PreviewOrder("script", Code: "return document.title", Frame: "phone.html"),
                new PreviewOrder("console", Frame: "phone.html"),
            ],
            preview.Orders);
    }

    [Theory]
    [InlineData("""{"action":"reload","target":"index.html"}""")]
    [InlineData("""{"action":"text","target":"index.html"}""")]
    [InlineData("""{"action":"script","target":"index.html","code":"return document.title"}""")]
    public async Task A_redundant_target_on_a_current_page_action_is_tolerated(string arguments)
    {
        (KernelBench bench, ScriptedPreview preview) = await BenchAsync(ModelScript.Call(("c1", "preview", arguments)), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("inspect it", Ct);

        // The target goes on to the Host and the pane, which take it only when it names the page that is open.
        Assert.Equal("index.html", Assert.Single(preview.Orders).Target);
        Assert.False(Assert.Single(bench.Model.Requests[1].ToolResults()).IsError);
    }

    [Theory]
    [InlineData("""{"action":"open","target":"mockups/","frame":"home.html"}""")]
    [InlineData("""{"action":"reload","frame":"home.html"}""")]
    [InlineData("""{"action":"requests","frame":"home.html"}""")]
    [InlineData("""{"action":"text","frame":""}""")]
    public async Task A_frame_is_taken_only_by_the_actions_that_read_one(string arguments)
    {
        (KernelBench bench, ScriptedPreview preview) = await BenchAsync(ModelScript.Call(("c1", "preview", arguments)), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("read it", Ct);

        Assert.Empty(preview.Orders);
        Assert.True(Assert.Single(bench.Model.Requests[1].ToolResults()).IsError);
    }

    [Fact]
    public async Task Without_the_desktop_a_board_is_not_offered_and_the_refusal_says_so_plainly()
    {
        (KernelBench bench, ScriptedPreview preview) = await BenchAsync(ModelScript.Call(("c1", "preview", """{"action":"open","target":"mockups/"}""")), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        preview.Answer = static _ => throw new ToolException(ErrorCodes.PreviewUnavailable, PreviewCalls.NoDesktop);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("show me the mockups", Ct);

        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(result.IsError);
        Assert.Contains(PreviewCalls.NoDesktop, result.Content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"action":"open","target":"../outside.html"}""")]
    [InlineData("""{"action":"open","target":"C:/Windows/win.ini"}""")]
    [InlineData("""{"action":"open","target":"https://example.org/"}""")]
    [InlineData("""{"action":"open","target":"http://localhost:3000/"}""")]
    [InlineData("""{"action":"open","target":"file:///C:/Windows/win.ini"}""")]
    [InlineData("""{"action":"open"}""")]
    [InlineData("""{"action":"script"}""")]
    [InlineData("""{"action":"text","code":"1"}""")]
    [InlineData("""{"action":"navigate","target":"index.html"}""")]
    public async Task Only_a_file_of_the_folder_is_opened_and_nothing_reaches_the_pane_otherwise(string arguments)
    {
        (KernelBench bench, ScriptedPreview preview) = await BenchAsync(ModelScript.Call(("c1", "preview", arguments)), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("open it", Ct);

        Assert.Empty(preview.Orders);
        Assert.True(Assert.Single(bench.Model.Requests[1].ToolResults()).IsError);
    }
}
