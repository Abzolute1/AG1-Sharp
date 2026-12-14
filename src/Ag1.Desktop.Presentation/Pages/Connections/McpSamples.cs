using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The scripted answers of MCP servers: a notes program on this PC with three tools, one of them changed since it was approved; a team
/// wiki at an address with two; and an old program turned off. A test of the program works, a test of the wiki fails as a server that
/// refuses its token does; the program's error output has a few lines. Adding and removing change what is listed, as the Host would.
/// </summary>
public static class McpSamples
{
    /// <summary>The notes program.</summary>
    public static McpServerBody Notes { get; } = new(
        "notes",
        "stdio",
        Enabled: true,
        IdentityDigest: new string('a', 64),
        Tools: [new McpToolBody("search_notes", "allow", "read", Approved: true), new McpToolBody("read_note", "allow", "read", Approved: true), new McpToolBody("append_note", "ask", "write", Approved: false)],
        Runs: "\"C:\\Users\\Owner\\tools\\notes-server.exe\" --vault \"C:\\Users\\Owner\\Notes\", contained in T1 (reads the workspace, writes nothing of it, no network), in the session's scratch directory",
        Tier: "T1",
        LiveSessions: 1);

    /// <summary>The team wiki.</summary>
    public static McpServerBody Wiki { get; } = new(
        "team-wiki",
        "http",
        Enabled: true,
        IdentityDigest: new string('b', 64),
        Tools: [new McpToolBody("search", "ask", "read", Approved: true), new McpToolBody("page", "ask", "read", Approved: true)],
        Runs: "https requests to https://wiki.example.com/mcp through the background service's egress, to that origin only");

    /// <summary>A program removed earlier.</summary>
    public static McpServerBody Old { get; } = new(
        "calendar",
        "stdio",
        Enabled: false,
        IdentityDigest: new string('c', 64),
        Tools: [],
        Runs: "\"C:\\Users\\Owner\\tools\\calendar-mcp.exe\", contained in T1 (reads the workspace, writes nothing of it, no network), in the session's scratch directory",
        Tier: "T1");

    /// <summary>The notes program's error output while it runs.</summary>
    public const string NotesErrors = "notes-server 2.4.1 starting\nvault: C:\\Users\\Owner\\Notes (1,204 notes)\nindex ready in 0.3 s\nwarning: note \"Inbox/old.md\" has no title; using its file name";

    /// <summary>
    /// Adds the answers of <c>mcp.*</c> and the granted folders of <see cref="FolderSamples"/> to <paramref name="calls"/>; the vault's are
    /// <see cref="ConnectionSamples"/>'.
    /// </summary>
    public static void Install(SampleSettingsCalls calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        var servers = new List<McpServerBody> { Notes, Wiki, Old };
        McpListBody List()
        {
            lock (servers)
            {
                return new McpListBody([.. servers]);
            }
        }

        _ = calls.On<EmptyBody, McpListBody>(UiMethods.McpList, _ => List())
            .On<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, _ => new WorkspaceListBody(FolderSamples.Folders))
            .On<McpTestBody, McpTestResultBody>(UiMethods.McpTest, Test)
            .On<McpStderrBody, McpStderrResultBody>(UiMethods.McpStderr, body => new McpStderrResultBody(
                body.Server,
                string.Equals(body.Server, Notes.Name, StringComparison.Ordinal) ? [new McpStderrEntryBody(new SessionId(0x0193a1b2_00aa), NotesErrors, 4120)] : []))
            .On<McpRemoveBody, McpListBody>(UiMethods.McpRemove, body =>
            {
                lock (servers)
                {
                    int at = servers.FindIndex(server => string.Equals(server.Name, body.Server, StringComparison.Ordinal));
                    if (at >= 0)
                    {
                        servers[at] = servers[at] with { Enabled = false, LiveSessions = 0 };
                    }
                }

                return List();
            })
            .On<McpToolApproveBody, McpCatalogBody>(UiMethods.McpToolApprove, body =>
            {
                lock (servers)
                {
                    int at = servers.FindIndex(server => string.Equals(server.Name, body.Server, StringComparison.Ordinal));
                    McpServerBody server = servers[at];
                    servers[at] = server with { Tools = [.. server.Tools.Select(tool => string.Equals(tool.Name, body.Tool, StringComparison.Ordinal) ? tool with { Permission = body.Permission ?? "ask", Approved = true } : tool)] };
                    return new McpCatalogBody(body.Server, [.. servers[at].Tools.Select(static tool => new McpCatalogToolBody(tool.Name, string.Empty, "{}", new string('4', 64), tool.Approved ? "approved" : "drifted", tool.Permission, tool.Effect))]);
                }
            })
            .On<McpRegisterBody, McpServerBody>(UiMethods.McpAdd, body =>
            {
                McpServerBody added = body.Stdio is { } stdio
                    ? new McpServerBody(stdio.Name, "stdio", true, new string('d', 64), [], "\"" + stdio.Executable + "\"" + string.Concat(stdio.Arguments.Select(static argument => " " + argument)) + ", contained in T1 (reads the workspace, writes nothing of it, no network), in the session's scratch directory", stdio.Tier ?? "T1")
                    : new McpServerBody(body.Http!.Name, "http", true, new string('e', 64), [], "https requests to " + body.Http.Endpoint + " through the background service's egress, to that origin only");
                lock (servers)
                {
                    _ = servers.RemoveAll(server => string.Equals(server.Name, added.Name, StringComparison.Ordinal));
                    servers.Add(added);
                }

                return added;
            });
    }

    /// <summary>A test's answer: a server being added (a candidate) lists its tools as waiting for approval; a known one as it stands.</summary>
    private static McpTestResultBody Test(McpTestBody body) => body.Candidate is not null
        ? new McpTestResultBody(body.Server, Ok: true, "It started and listed 2 tools, both waiting for your approval.", [new McpCatalogToolBody("search", "Searches.", "{}", new string('5', 64), "unapproved"), new McpCatalogToolBody("open", "Opens one.", "{}", new string('6', 64), "unapproved")], 620, 140, string.Empty, Revision: "2025-06-18")
        : Known(body);

    private static McpTestResultBody Known(McpTestBody body) => body.Server switch
    {
        "notes" => new McpTestResultBody(
            "notes",
            Ok: true,
            "It runs \"C:\\Users\\Owner\\tools\\notes-server.exe\". It started and answered the handshake in 0.84 s, speaking revision 2025-06-18, and listed 3 tools in 0.21 s: 2 approved, 1 waiting for your approval.",
            [
                new McpCatalogToolBody("search_notes", "Searches the notes.", "{}", new string('1', 64), "approved", "allow", "read"),
                new McpCatalogToolBody("read_note", "Reads one note.", "{}", new string('2', 64), "approved", "allow", "read"),
                new McpCatalogToolBody("append_note", "Adds a line to a note.", "{}", new string('3', 64), "drifted"),
            ],
            StartMilliseconds: 840,
            ListMilliseconds: 210,
            Stderr: "notes-server 2.4.1 starting\nindex ready in 0.3 s",
            Revision: "2025-06-18",
            ServerName: "notes-server",
            ServerVersion: "2.4.1"),
        "team-wiki" => new McpTestResultBody(
            "team-wiki",
            Ok: false,
            "It runs https requests to https://wiki.example.com/mcp through the background service's egress, to that origin only. It failed at start and handshake: the server answered 401 Unauthorized: its token was refused (AG1-MCP-021)",
            [],
            StartMilliseconds: 320,
            ListMilliseconds: 0,
            Stderr: string.Empty,
            FailedAt: "start and handshake",
            ErrorCode: "AG1-MCP-021"),
        _ => new McpTestResultBody(body.Server, Ok: true, "It started and listed 0 tools.", [], 410, 90, string.Empty, Revision: "2025-06-18"),
    };
}
