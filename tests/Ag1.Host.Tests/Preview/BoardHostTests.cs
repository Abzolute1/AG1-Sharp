using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Preview;

/// <summary>
/// The mockup board through a real Host (design spec P9.0b, plan revision 177), with a test client as the desktop's pane: the model's
/// <c>open</c> of a folder reaches the pane as a board, whose page and listing the folder's file server serves under its key; a folder that
/// is not there is refused in words; the owner counts and opens a board without a model, and the layout they leave is kept by workspace and
/// folder and found again after the Host starts again; and only the owner's desktop may do so.
/// </summary>
public sealed class BoardHostTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_models_open_of_a_folder_reaches_the_pane_as_a_board_served_under_its_key()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient pane = await bench.ConnectAsync();
        _ = await pane.AttachPreviewAsync();
        pane.OnPreview = static asked => new PreviewAnswerBody(asked.RequestId, Text: "Board of mockups/: 2 mockups.", Origin: asked.Location is { } location ? OriginOf(location) : null);
        string folder = bench.NewDirectory();
        Directory.CreateDirectory(Path.Combine(folder, "mockups"));
        await File.WriteAllTextAsync(Path.Combine(folder, "mockups", "home.html"), "<title>Home</title>", Ct);
        await File.WriteAllTextAsync(Path.Combine(folder, "mockups", "phone.html"), """<meta name="ag1s-frame" content="width=390,height=844">""", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "preview", """{"action":"open","target":"mockups/"}""")),
            ModelScript.Call(("c2", "preview", """{"action":"text","frame":"phone.html"}""")),
            ModelScript.Say("Done.")));

        _ = await owner.PromptAsync(session.SessionId, "Show me the mockups.").WaitAsync(Bound, Ct);

        PreviewRequestBody[] asked = [.. pane.EventsOf<PreviewRequestBody>(PreviewMethods.Requested)];
        Assert.Equal((PreviewActions.Open, "mockups", "mockups/"), (asked[0].Action, asked[0].Board, asked[0].Name));
        Assert.EndsWith("/.ag1s/board/mockups/", asked[0].Location, StringComparison.Ordinal);
        Assert.Equal((PreviewActions.Text, "phone.html", (string?)null), (asked[1].Action, asked[1].Frame, asked[1].Board));
        var board = new Uri(asked[0].Location!);
        Assert.Contains("/.ag1s/board.js", await GetAsync(board, asked[0].Key), StringComparison.Ordinal);
        string listing = Body(await GetAsync(new Uri(board, "/.ag1s/list/mockups/"), asked[0].Key));
        using JsonDocument list = JsonDocument.Parse(listing);
        Assert.Equal("home.html phone.html", string.Join(" ", list.RootElement.GetProperty("frames").EnumerateArray().Select(static frame => frame.GetProperty("file").GetString())));
        Assert.StartsWith("HTTP/1.1 403 ", await GetAsync(board, key: null), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_folder_that_is_not_there_is_refused_in_words_and_reaches_no_pane()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient pane = await bench.ConnectAsync();
        _ = await pane.AttachPreviewAsync();
        string folder = bench.NewDirectory();
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "preview", """{"action":"open","target":"mockups/"}""")),
            ModelScript.Say("Done.")));

        _ = await owner.PromptAsync(session.SessionId, "Show me the mockups.").WaitAsync(Bound, Ct);

        Assert.Empty(pane.EventsOf<PreviewRequestBody>(PreviewMethods.Requested));
        Ag1.Contracts.Events.OpFailed failed = Assert.Single((await bench.EventsAsync()).OfType<Ag1.Contracts.Events.OpFailed>());
        Assert.Equal(Ag1.Domain.Errors.ErrorCodes.PreviewRefused.Value, failed.ErrorCode);
        Assert.Equal(
            "There is no folder mockups in this chat's folder, so no board was opened. Write a mockup into it first, such as mockups/home.html.",
            (await bench.ReceiptAsync(failed.ResultDigest)).Error!.Message);
    }

    [Fact]
    public async Task The_owner_opens_a_board_without_a_model_and_its_layout_is_found_again_after_the_host_starts_again()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        string folder = bench.NewDirectory();
        Directory.CreateDirectory(Path.Combine(folder, "mockups"));
        await File.WriteAllTextAsync(Path.Combine(folder, "mockups", "home.html"), "<title>Home</title>", Ct);
        await File.WriteAllTextAsync(Path.Combine(folder, "mockups", "logo.svg"), """<svg viewBox="0 0 640 480"></svg>""", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Done.")));

        PreviewBoardResultBody counted = await owner.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, new PreviewBoardBody(session.SessionId));
        PreviewBoardResultBody opened = await owner.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, new PreviewBoardBody(session.SessionId, Open: true));
        var layout = new BoardLayoutBody([new BoardFrameBody("home.html", 2400, 900, 1024, 700), new BoardFrameBody("logo.svg", 0, 0)], new BoardViewBody(-300, 25, 0.4));
        _ = await owner.CallAsync<PreviewBoardSaveBody, EmptyBody>(PreviewMethods.BoardSave, new PreviewBoardSaveBody(session.SessionId, "mockups", layout));
        await bench.RestartAsync();
        TestClient again = await bench.ConnectAsync();
        PreviewBoardResultBody reopened = await again.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, new PreviewBoardBody(session.SessionId, Open: true));
        string listing = Body(await GetAsync(new Uri(new Uri(reopened.Location!), "/.ag1s/list/mockups/"), reopened.Key));

        Assert.Equal(("mockups", 2, (string?)null), (counted.Folder, counted.Count, counted.Location));
        Assert.EndsWith("/.ag1s/board/mockups/", opened.Location, StringComparison.Ordinal);
        Assert.NotNull(opened.Key);
        using JsonDocument list = JsonDocument.Parse(listing);
        JsonElement view = list.RootElement.GetProperty("view");
        Assert.Equal((-300, 25, 0.4), (view.GetProperty("x").GetDouble(), view.GetProperty("y").GetDouble(), view.GetProperty("zoom").GetDouble()));
        JsonElement home = list.RootElement.GetProperty("frames").EnumerateArray().Single(static frame => string.Equals(frame.GetProperty("file").GetString(), "home.html", StringComparison.Ordinal));
        Assert.Equal((2400, 900, 1024, 700, true), (home.GetProperty("x").GetDouble(), home.GetProperty("y").GetDouble(), home.GetProperty("width").GetDouble(), home.GetProperty("height").GetDouble(), home.GetProperty("sized").GetBoolean()));
    }

    [Fact]
    public async Task A_folder_that_is_no_board_or_a_layout_out_of_bounds_is_refused()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        string folder = bench.NewDirectory();
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        Directory.CreateDirectory(Path.Combine(folder, "mockups"));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Done.")));

        HostCallException missing = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, new PreviewBoardBody(session.SessionId, "designs", Open: true)));
        HostCallException harness = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, new PreviewBoardBody(session.SessionId, ".ag1s", Open: true)));
        _ = await owner.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, new PreviewBoardBody(session.SessionId, Open: true));
        await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<PreviewBoardSaveBody, EmptyBody>(PreviewMethods.BoardSave, new PreviewBoardSaveBody(session.SessionId, "mockups", new BoardLayoutBody([], new BoardViewBody(0, 0, 100)))));
        await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<PreviewBoardSaveBody, EmptyBody>(PreviewMethods.BoardSave, new PreviewBoardSaveBody(session.SessionId, "other", new BoardLayoutBody([]))));

        Assert.Equal("There is no folder designs in this chat's folder, so there is no board to open.", missing.Message);
        Assert.Contains("folder of the workspace", harness.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_the_owners_desktop_may_count_open_or_keep_a_board()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        SessionId session = SessionId.Parse("ses_0000000000000000000000000000000a");

        await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, new PreviewBoardBody(session, Open: true)));
        await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<PreviewBoardSaveBody, EmptyBody>(PreviewMethods.BoardSave, new PreviewBoardSaveBody(session, "mockups", new BoardLayoutBody([]))));
        Assert.Contains(PreviewMethods.Board, PreviewMethods.OwnerOnly, StringComparer.Ordinal);
        Assert.Contains(PreviewMethods.BoardSave, PreviewMethods.OwnerOnly, StringComparer.Ordinal);
    }

    private static string OriginOf(string location)
    {
        var address = new Uri(location);
        return address.Scheme + "://" + address.Authority;
    }

    private static string Body(string reply) => reply[(reply.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..];

    private static async Task<string> GetAsync(Uri address, string? key)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, address.Port, Ct);
        NetworkStream stream = client.GetStream();
        string head = string.Create(CultureInfo.InvariantCulture, $"GET {address.PathAndQuery} HTTP/1.1\r\nHost: 127.0.0.1:{address.Port}\r\n")
            + (key is null ? string.Empty : $"{PreviewMethods.KeyHeader}: {key}\r\n") + "\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), Ct);
        using var read = new MemoryStream();
        await stream.CopyToAsync(read, Ct);
        return Encoding.UTF8.GetString(read.ToArray());
    }
}
