using System.CommandLine;
using System.Globalization;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s mcp remove</c> and <c>ag1s mcp test</c> (audit 2026-12-02, item 7). Remove disables a server and ends it wherever it
/// runs. Test starts a server apart from any session, initializes it, lists its tools and ends it, and says in plain words how
/// each step went, with what it wrote on stderr; the server's own words are cleaned of terminal controls before they are shown.
/// </summary>
internal static class McpSetupCommands
{
    private const int MaxStderrLines = 40;

    /// <summary>A server's lines under its first in <c>list</c> and after <c>add</c>: what runs, its lifecycle, where it runs now.</summary>
    public static void WriteServer(CliContext context, McpServerBody server)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(server);
        if (server.Runs is { } runs)
        {
            context.Terminal.Write($"  runs: {runs}\n");
        }

        if (server.Lifecycle is { } life)
        {
            string own = life.ToolSeconds is { Count: > 0 } tools ? "; " + string.Join(", ", tools.Select(static tool => tool.Key + " " + tool.Value.ToString(CultureInfo.InvariantCulture) + " s")) : string.Empty;
            context.Terminal.Write(string.Create(CultureInfo.InvariantCulture, $"  ended after {life.IdleSeconds} s unused; a call may go {life.CallSeconds} s without word and take {life.CallMaxSeconds} s at most{own}; running in {server.LiveSessions} sessions\n"));
        }
    }

    public static Command Remove(CliContext context)
    {
        var server = new Argument<string>("server") { Description = "The server's name." };
        var command = new Command("remove", "Remove an MCP server: it is disabled, and ended wherever it runs. Add it again to use it.");
        command.Arguments.Add(server);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            McpListBody listed = await link.CallAsync<McpRemoveBody, McpListBody>(UiMethods.McpRemove, new McpRemoveBody(parsed.GetValue(server)!), token).ConfigureAwait(false);
            context.Terminal.Write($"removed  {parsed.GetValue(server)}\n");
            foreach (McpServerBody remaining in listed.Servers.Where(static remaining => remaining.Enabled))
            {
                context.Terminal.Write($"{remaining.Name}  {remaining.Transport}  enabled\n");
            }

            return ExitCodes.Success;
        }, token));
        return command;
    }

    public static Command Test(CliContext context)
    {
        var server = new Argument<string>("server") { Description = "The server's name." };
        var workspace = new Option<string?>("--workspace") { Description = "The granted workspace a stdio server is started for; an HTTP server needs none." };
        var command = new Command("test", "Start a server contained, apart from any session, list its tools, end it, and say how it went.");
        command.Arguments.Add(server);
        command.Options.Add(workspace);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            Domain.Ids.WorkspaceId? workspaceId = null;
            if (parsed.GetValue(workspace) is { } directory)
            {
                if (await Admin.FindWorkspaceAsync(context, link, directory, offerGrant: false, script: null, token).ConfigureAwait(false) is not { } found)
                {
                    return ExitCodes.Failure;
                }

                workspaceId = found.WorkspaceId;
            }

            McpTestResultBody result = await link.CallAsync<McpTestBody, McpTestResultBody>(UiMethods.McpTest, new McpTestBody(parsed.GetValue(server)!, workspaceId), token).ConfigureAwait(false);
            Write(context, result);
            return result.Ok ? ExitCodes.Success : ExitCodes.Failure;
        }, token));
        return command;
    }

    internal static void Write(CliContext context, McpTestResultBody result)
    {
        context.Terminal.Write($"{(result.Ok ? "ok" : "failed")}  {result.Server}\n{Sanitizer.Clean(result.Summary)}\n");
        if (result.ServerName is { } name)
        {
            context.Terminal.Write($"It calls itself {Sanitizer.Clean(name)} {Sanitizer.Clean(result.ServerVersion ?? string.Empty)}.\n");
        }

        if (result.Tools.Count > 0)
        {
            McpCommands.WriteCatalog(context, new McpCatalogBody(result.Server, result.Tools));
        }

        if (result.Stderr.Length > 0)
        {
            string[] lines = result.Stderr.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
            context.Terminal.Write($"Its stderr (the last {Math.Min(lines.Length, MaxStderrLines)} lines):\n");
            foreach (string line in lines.TakeLast(MaxStderrLines))
            {
                context.Terminal.Write($"  {Sanitizer.Clean(line)}\n");
            }
        }
    }
}
