using System.Net;
using System.Net.Sockets;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Preview;
using Ag1.Host.Preview;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Preview;

/// <summary>
/// The preview through a real Host (design spec P9.0, plan revision 167), with a test client as the desktop's pane: a session loaded
/// while no pane is attached is not offered the tool; one loaded while a pane is attached sends its actions to that pane and no other, with
/// its folder served on 127.0.0.1 under a key; a pane that closes mid-call ends the call with a plain refusal and the turn goes on; and
/// only the owner's desktop may attach.
/// </summary>
public sealed class PreviewHostTests
{
    private const string Open = """{"action":"open","target":"index.html"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task Host_status_reports_when_a_preview_pane_is_attached()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient pane = await bench.ConnectAsync();

        Assert.False((await owner.StatusAsync()).PreviewAttached);
        _ = await pane.AttachPreviewAsync();
        Assert.True((await owner.StatusAsync()).PreviewAttached);

        // Asked at once after the pane's close returns (2026-12-11: before, the Host waited for its read of the pipe to end, and said
        // attached in two runs of three; it now asks the pipe).
        await pane.DisposeAsync();
        Assert.False((await owner.StatusAsync()).PreviewAttached);
    }

    [Fact]
    public async Task Without_a_pane_attached_no_action_is_sent_anywhere_and_the_session_reads_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        string folder = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(folder, "index.html"), "<p>Hi</p>", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "preview", Open)), ModelScript.Say("Done.")));

        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "Look at it.").WaitAsync(Bound, Ct);

        Assert.Equal(TurnOutcome.EndTurn, turn.Outcome);
        Assert.Empty(owner.EventsOf<PreviewRequestBody>(PreviewMethods.Requested));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Empty(events.OfType<SessionTainted>());
        Assert.Empty(events.OfType<OpStarted>());
    }

    [Fact]
    public async Task With_a_pane_attached_an_open_goes_to_that_pane_alone_and_the_folder_is_served_under_its_key_on_loopback()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient pane = await bench.ConnectAsync();
        _ = await pane.AttachPreviewAsync();
        pane.OnPreview = static asked => new PreviewAnswerBody(asked.RequestId, Text: "Hi", Origin: Origin(asked.Location!));
        string folder = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(folder, "index.html"), "<p>Hi</p>", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "preview", Open)), ModelScript.Say("Done.")));

        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "Look at it.").WaitAsync(Bound, Ct);

        Assert.Equal(TurnOutcome.EndTurn, turn.Outcome);
        Assert.Empty(owner.EventsOf<PreviewRequestBody>(PreviewMethods.Requested));
        PreviewRequestBody asked = Assert.Single(pane.EventsOf<PreviewRequestBody>(PreviewMethods.Requested));
        Assert.Equal((session.SessionId, PreviewActions.Open, "index.html"), (asked.SessionId, asked.Action, asked.Name));
        Assert.StartsWith("http://127.0.0.1:", asked.Location, StringComparison.Ordinal);
        Assert.EndsWith("/index.html", asked.Location, StringComparison.Ordinal);
        Assert.True(Assert.Single(await pane.PreviewAnswers).Accepted);
        Assert.Equal(new SessionTainted("web:" + Origin(asked.Location!), Assert.Single((await bench.EventsAsync()).OfType<OpStarted>()).OperationId), Assert.Single((await bench.EventsAsync()).OfType<SessionTainted>()));

        // The page is there for the pane, with the key; without it, nothing is.
        var address = new Uri(asked.Location!);
        Assert.EndsWith("<p>Hi</p>", await GetAsync(address, asked.Key), StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 403 ", await GetAsync(address, key: null), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pane_that_closes_mid_call_ends_the_call_with_a_plain_refusal_and_the_turn_goes_on()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient pane = await bench.ConnectAsync();
        _ = await pane.AttachPreviewAsync();
        string folder = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(folder, "index.html"), "<p>Hi</p>", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "preview", Open)), ModelScript.Say("Done.")));

        Task<TurnResultBody> turn = owner.PromptAsync(session.SessionId, "Look at it.");
        await pane.WaitForAsync<PreviewRequestBody>(PreviewMethods.Requested, static _ => true, turn).WaitAsync(Bound, Ct);
        await pane.DisposeAsync();
        TurnResultBody ended = await turn.WaitAsync(Bound, Ct);

        Assert.Equal(TurnOutcome.EndTurn, ended.Outcome);
        OpFailed failed = Assert.Single((await bench.EventsAsync()).OfType<OpFailed>());
        Assert.Equal(ErrorCodes.PreviewUnavailable.Value, failed.ErrorCode);
    }

    [Fact]
    public async Task A_target_on_an_action_of_the_open_page_reaches_the_pane_as_the_name_it_must_match()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient pane = await bench.ConnectAsync();
        _ = await pane.AttachPreviewAsync();
        pane.OnPreview = static asked => new PreviewAnswerBody(asked.RequestId, Text: "Hi", Origin: "http://127.0.0.1:50123");
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "preview", """{"action":"text","target":"pages\\about.html"}""")),
            ModelScript.Call(("c2", "preview", """{"action":"reload","target":"mockups/"}""")),
            ModelScript.Call(("c3", "preview", """{"action":"console"}""")),
            ModelScript.Say("Done.")));

        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "Read it.").WaitAsync(Bound, Ct);

        Assert.Equal(TurnOutcome.EndTurn, turn.Outcome);
        Assert.Equal(
            [(PreviewActions.Text, "pages/about.html"), (PreviewActions.Reload, "mockups/"), (PreviewActions.Console, null)],
            pane.EventsOf<PreviewRequestBody>(PreviewMethods.Requested).Select(static asked => (asked.Action, asked.Name)));
    }

    [Theory]
    [InlineData(PreviewActions.Text, "https://example.org/")]
    [InlineData(PreviewActions.Reload, "http://localhost:3000/")]
    [InlineData(PreviewActions.Console, "../outside.html")]
    [InlineData(PreviewActions.Tree, "C:/Windows/win.ini")]
    public async Task A_target_that_is_no_file_of_the_folder_is_refused_before_the_pane_is_asked(string action, string target)
    {
        var preview = new SessionPreview(new PreviewBroker(TimeProvider.System), null!, Domain.Ids.SessionId.Parse("ses_0000000000000000000000000000000a"));

        ToolException refused = await Assert.ThrowsAsync<ToolException>(() => preview.RunAsync(new PreviewOrder(action, target), Ct));

        Assert.Equal(ErrorCodes.PreviewRefused, refused.Code);
        Assert.Equal("The target names no file of this folder, so nothing was done. Leave target out to act on the page the preview shows, or open a file of this folder first with open, such as index.html.", refused.Message);
    }

    [Fact]
    public async Task An_answer_from_a_connection_that_was_not_asked_is_not_taken()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient pane = await bench.ConnectAsync();
        _ = await pane.AttachPreviewAsync();
        pane.OnPreview = static _ => null;
        string folder = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(folder, "index.html"), "<p>Hi</p>", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "preview", Open)), ModelScript.Say("Done.")));

        Task<TurnResultBody> turn = owner.PromptAsync(session.SessionId, "Look at it.");
        await pane.WaitForAsync<PreviewRequestBody>(PreviewMethods.Requested, static _ => true, turn).WaitAsync(Bound, Ct);
        PreviewRequestBody asked = Assert.Single(pane.EventsOf<PreviewRequestBody>(PreviewMethods.Requested));
        PreviewAnswerResultBody stranger = await owner.CallAsync<PreviewAnswerBody, PreviewAnswerResultBody>(PreviewMethods.Answer, new PreviewAnswerBody(asked.RequestId, Text: "forged"));
        PreviewAnswerResultBody own = await pane.CallAsync<PreviewAnswerBody, PreviewAnswerResultBody>(PreviewMethods.Answer, new PreviewAnswerBody(asked.RequestId, Text: "real", Origin: Origin(asked.Location!)));
        _ = await turn.WaitAsync(Bound, Ct);

        Assert.False(stranger.Accepted);
        Assert.True(own.Accepted);
    }

    [Fact]
    public async Task Only_the_owners_desktop_may_attach_answer_or_ask_about_a_site()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        await Assert.ThrowsAsync<HostCallException>(() => automation.AttachPreviewAsync());
        await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<PreviewAnswerBody, PreviewAnswerResultBody>(PreviewMethods.Answer, new PreviewAnswerBody("x")));
        await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<PreviewSiteBody, PreviewSiteResultBody>(PreviewMethods.Site, new PreviewSiteBody(default, "https://example.org/")));
    }

    [Fact]
    public async Task A_page_reaching_for_this_computer_or_its_network_is_refused_in_every_level_and_a_public_site_follows_the_chats_level()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        owner.OnApproval = static shown => string.Equals(shown.Tool, "preview", StringComparison.Ordinal) ? new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Approve, shown.DisplayDigests()) : null;
        _ = await owner.SetModeAsync("full-access");
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Done.")));

        async Task<PreviewSiteResultBody> AskAsync(string location) => await owner.CallAsync<PreviewSiteBody, PreviewSiteResultBody>(PreviewMethods.Site, new PreviewSiteBody(session.SessionId, location)).WaitAsync(Bound, Ct);

        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.PrivateAddress, "192.168.1.10"), await AskAsync("http://192.168.1.10/api"));
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.PrivateAddress, "127.0.0.1"), await AskAsync("http://127.0.0.1:8080/"));
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.PrivateAddress, "169.254.169.254"), await AskAsync("http://169.254.169.254/latest/meta-data"));
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.PrivateAddress, "::1"), await AskAsync("https://[::1]:8443/"));
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.PrivateAddress, "localhost"), await AskAsync("http://localhost:3000/"));

        // A name the public Internet would not know is refused before it is looked up, in Full access too.
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.PrivateAddress, "printer.local"), await AskAsync("https://printer.local/status"));
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.PrivateAddress, "intranet"), await AskAsync("https://intranet/"));
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.PrivateAddress, "cdn.test"), await AskAsync("https://cdn.test/lib.png"));
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.NotAllowed), await AskAsync("http://example.org/"));
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.NotAllowed), await AskAsync("ws://93.184.215.14/"));
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.NotAllowed), await AskAsync("file:///C:/Windows/win.ini"));

        // Full access, nothing untrusted read yet: a public site loads unasked.
        Assert.Equal(new PreviewSiteResultBody(true), await AskAsync("https://93.184.215.14/lib.js"));
        Assert.Empty(SiteQuestions(owner));

        // Locked down: refused, unasked.
        _ = await owner.SetModeAsync("locked-down");
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.SiteRefused), await AskAsync("https://93.184.215.14/lib.js"));
        Assert.Empty(SiteQuestions(owner));

        // Standard: asked once for the site, then remembered for the folder.
        _ = await owner.SetModeAsync("standard");
        Assert.Equal(new PreviewSiteResultBody(true), await AskAsync("https://93.184.215.14/lib.js"));
        Assert.Equal(new PreviewSiteResultBody(true), await AskAsync("https://93.184.215.14/other.js"));
        ApprovalRequestedBody shown = Assert.Single(SiteQuestions(owner));
        Assert.Equal("preview", shown.Tool);
        Assert.Contains(shown.Fields, static field => string.Equals(field.Value, "https://93.184.215.14", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Domain.Policy.SessionMode.Standard, false, null, false, null)]
    [InlineData(Domain.Policy.SessionMode.Standard, false, null, true, true)]
    [InlineData(Domain.Policy.SessionMode.Standard, true, null, true, null)]
    [InlineData(Domain.Policy.SessionMode.Standard, true, false, true, false)]
    [InlineData(Domain.Policy.SessionMode.FullAccess, false, null, false, true)]
    [InlineData(Domain.Policy.SessionMode.FullAccess, true, null, false, null)]
    [InlineData(Domain.Policy.SessionMode.FullAccess, true, true, false, true)]
    [InlineData(Domain.Policy.SessionMode.Interactive, false, true, true, false)]
    [InlineData(Domain.Policy.SessionMode.ReadOnly, false, true, true, false)]
    [InlineData(Domain.Policy.SessionMode.None, false, null, true, false)]
    public void A_public_site_loads_asks_or_is_refused_as_the_level_and_the_chats_taint_say(Domain.Policy.SessionMode mode, bool tainted, bool? answered, bool remembered, bool? decided) =>
        Assert.Equal(decided, PreviewSites.Decide(mode, tainted, answered, remembered));

    private static ApprovalRequestedBody[] SiteQuestions(TestClient owner) =>
        [.. owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Where(static asked => string.Equals(asked.Tool, "preview", StringComparison.Ordinal))];

    private static string Origin(string location)
    {
        var uri = new Uri(location);
        return $"{uri.Scheme}://{uri.Authority}";
    }

    private static async Task<string> GetAsync(Uri address, string? key)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, address.Port, Ct);
        NetworkStream stream = client.GetStream();
        string request = $"GET {address.PathAndQuery} HTTP/1.1\r\nHost: {address.Authority}\r\n" + (key is null ? string.Empty : $"{WorkspaceFileServer.KeyHeader}: {key}\r\n") + "\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), Ct);
        using var read = new MemoryStream();
        await stream.CopyToAsync(read, Ct);
        return Encoding.UTF8.GetString(read.ToArray());
    }
}
