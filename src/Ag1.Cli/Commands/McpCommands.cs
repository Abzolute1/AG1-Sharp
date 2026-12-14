using System.CommandLine;
using Ag1.Cli.Approvals;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s mcp list|add|remove|test</c>, with <c>tools</c> and <c>approve</c>, and <c>register</c> as the older name of <c>add</c>
/// (P7.4 contract 3; plan revision 110, design notes C9; audit 2026-12-02, item 7). Adding a server is a
/// host-control action: the Host shows exactly what will run and in which tier on the approval screen, and asks before it records
/// it; offline <c>--approve-script</c> answers instead. The vault's values are named by reference only.
/// </summary>
internal static class McpCommands
{
    private const int MaxDescription = 100;

    public static Command Create(CliContext context)
    {
        var command = new Command("mcp", "Add, test, list and remove the MCP servers the agent may use.");
        var add = new Command("add", "Add an MCP server from the catalog by its id, or by hand with stdio or http; the Host shows you exactly what will run and asks you first.");
        add.Subcommands.Add(Stdio(context));
        add.Subcommands.Add(Http(context));
        command.Subcommands.Add(add);
        var register = new Command("register", "The older name of add.");
        register.Subcommands.Add(Stdio(context));
        register.Subcommands.Add(Http(context));
        command.Subcommands.Add(register);
        command.Subcommands.Add(McpSetupCommands.Remove(context));
        command.Subcommands.Add(McpSetupCommands.Test(context));
        var list = new Command("list", "List the registered MCP servers and their approved or drifted tools.");
        list.SetAction((_, token) => ListAsync(context, token));
        command.Subcommands.Add(list);
        command.Subcommands.Add(Tools(context));
        command.Subcommands.Add(Approve(context));
        McpCatalogCommands.AddTo(context, command, add);
        return command;
    }

    public static Task<int> ListAsync(CliContext context, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        McpListBody listed = await link.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        foreach (McpServerBody server in listed.Servers)
        {
            context.Terminal.Write($"{server.Name}  {server.Transport}  {(server.Enabled ? "enabled" : "disabled")}  {server.IdentityDigest}\n");
            McpSetupCommands.WriteServer(context, server);
            foreach (McpToolBody tool in server.Tools)
            {
                context.Terminal.Write($"  {Sanitizer.Clean(tool.Name)}  {(tool.Approved ? "approved" : "drifted")}  {tool.Permission}  {tool.Effect}\n");
            }
        }

        if (listed.Servers.Count == 0)
        {
            context.Terminal.WriteError("ag1s: no MCP server is registered. Add one with:  ag1s mcp add stdio <name> <executable>");
        }

        return ExitCodes.Success;
    }, cancellationToken);

    private static Command Stdio(CliContext context)
    {
        var name = new Argument<string>("name") { Description = "The server's name: a lower-case letter, then up to 31 lower-case letters, digits, _ or -." };
        var executable = new Argument<string>("executable") { Description = "The server's program." };
        var arguments = new Argument<string[]>("arguments") { Description = "Its arguments; put -- before them when one starts with -.", Arity = ArgumentArity.ZeroOrMore };
        var variable = new Option<string[]>("--var") { Description = "An environment variable from the vault, as NAME=reference. May be given again." };
        var tier = new Option<string?>("--tier") { Description = "The tier it runs in: T1 (the default) or T2. No tier has the network; reach a networked server with: add http." };
        var approveScript = WorkspaceCommands.ApproveScriptOption();
        var command = new Command("stdio", "A program the Host starts contained on a session's first use, and keeps for the session.");
        command.Arguments.Add(name);
        command.Arguments.Add(executable);
        command.Arguments.Add(arguments);
        command.Options.Add(variable);
        command.Options.Add(tier);
        McpLifecycleOptions life = McpLifecycleOptions.AddTo(command);
        if (context.Offline)
        {
            command.Options.Add(approveScript);
        }

        command.SetAction((parsed, token) =>
        {
            var variables = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string given in parsed.GetValue(variable) ?? [])
            {
                int equals = given.IndexOf('=', StringComparison.Ordinal);
                if (equals < 1 || equals == given.Length - 1)
                {
                    context.Terminal.WriteError("ag1s: a variable is written NAME=reference, the reference naming a value in the vault.");
                    return Task.FromResult(ExitCodes.Usage);
                }

                variables[given[..equals]] = given[(equals + 1)..];
            }

            if (!life.TryRead(context, parsed, out McpLifecycleBody? lifecycle))
            {
                return Task.FromResult(ExitCodes.Usage);
            }

            var body = new McpRegisterBody(new McpStdioBody(parsed.GetValue(name)!, Path.GetFullPath(parsed.GetValue(executable)!), [.. parsed.GetValue(arguments) ?? []], variables, parsed.GetValue(tier), lifecycle));
            return Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => RegisterAsync(context, body, script, token), token);
        });
        return command;
    }

    private static Command Http(CliContext context)
    {
        var name = new Argument<string>("name") { Description = "The server's name: a lower-case letter, then up to 31 lower-case letters, digits, _ or -." };
        var endpoint = new Argument<string>("endpoint") { Description = "Its https endpoint." };
        var header = new Option<string[]>("--header") { Description = "A header from the vault, as Name=reference or Name=reference:prefix. May be given again." };
        var approveScript = WorkspaceCommands.ApproveScriptOption();
        var command = new Command("http", "A server the Host reaches through its egress, by https only.");
        command.Arguments.Add(name);
        command.Arguments.Add(endpoint);
        command.Options.Add(header);
        McpLifecycleOptions life = McpLifecycleOptions.AddTo(command);
        if (context.Offline)
        {
            command.Options.Add(approveScript);
        }

        command.SetAction((parsed, token) =>
        {
            var headers = new List<McpHeaderBody>();
            foreach (string given in parsed.GetValue(header) ?? [])
            {
                int equals = given.IndexOf('=', StringComparison.Ordinal);
                if (equals < 1 || equals == given.Length - 1)
                {
                    context.Terminal.WriteError("ag1s: a header is written Name=reference or Name=reference:prefix, the reference naming a value in the vault.");
                    return Task.FromResult(ExitCodes.Usage);
                }

                string rest = given[(equals + 1)..];
                int colon = rest.IndexOf(':', StringComparison.Ordinal);
                headers.Add(colon < 0 ? new McpHeaderBody(given[..equals], rest) : new McpHeaderBody(given[..equals], rest[..colon], rest[(colon + 1)..]));
            }

            if (!life.TryRead(context, parsed, out McpLifecycleBody? lifecycle))
            {
                return Task.FromResult(ExitCodes.Usage);
            }

            var body = new McpRegisterBody(Http: new McpHttpBody(parsed.GetValue(name)!, parsed.GetValue(endpoint)!, headers, lifecycle));
            return Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => RegisterAsync(context, body, script, token), token);
        });
        return command;
    }

    /// <summary>The catalog, one line per tool, the server's words sanitized and its description cut to its first line (C10).</summary>
    public static void WriteCatalog(CliContext context, McpCatalogBody catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        foreach (McpCatalogToolBody tool in catalog.Tools)
        {
            string trust = tool.Permission is { } permission ? $"  {permission}  {tool.Effect}" : string.Empty;
            context.Terminal.Write($"{Sanitizer.Clean(tool.Name)}  {tool.State}{trust}  {FirstLine(tool.Description)}\n");
        }

        if (catalog.Tools.Count == 0)
        {
            context.Terminal.WriteError($"ag1s: MCP server '{catalog.Server}' lists no tool.");
        }
    }

    private static string FirstLine(string? description)
    {
        string line = Sanitizer.Clean((description ?? string.Empty).Split('\n', 2)[0]).Trim();
        return line.Length <= MaxDescription ? line : string.Concat(line.AsSpan(0, MaxDescription - 1), "…");
    }

    private static Command Tools(CliContext context)
    {
        var server = new Argument<string>("server") { Description = "The server's name." };
        var workspace = WorkspaceOption();
        var command = new Command("tools", "Start a server contained and list its tools and how each stands; an approved tool listed differently becomes drifted.");
        command.Arguments.Add(server);
        command.Options.Add(workspace);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            if (await Admin.FindWorkspaceAsync(context, link, parsed.GetValue(workspace)!, offerGrant: false, script: null, token).ConfigureAwait(false) is not { } found)
            {
                return ExitCodes.Failure;
            }

            McpCatalogBody catalog = await link.CallAsync<McpToolsBody, McpCatalogBody>(UiMethods.McpTools, new McpToolsBody(parsed.GetValue(server)!, found.WorkspaceId), token).ConfigureAwait(false);
            WriteCatalog(context, catalog);
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Approve(CliContext context)
    {
        var server = new Argument<string>("server") { Description = "The server's name." };
        var tool = new Argument<string>("tool") { Description = "The tool's name, as the server lists it." };
        var permission = new Option<string?>("--permission") { Description = "ask (the default), allow or deny." };
        var effect = new Option<string?>("--effect") { Description = "unknown (the default), read, write or consequential. unknown and consequential always ask." };
        var workspace = WorkspaceOption();
        var approveScript = WorkspaceCommands.ApproveScriptOption();
        var command = new Command("approve", "Approve one tool of a server with a permission and an effect; the Host shows you what the server lists now first.");
        command.Arguments.Add(server);
        command.Arguments.Add(tool);
        command.Options.Add(permission);
        command.Options.Add(effect);
        command.Options.Add(workspace);
        if (context.Offline)
        {
            command.Options.Add(approveScript);
        }

        command.SetAction((parsed, token) => Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => Admin.WithHostAsync(context, start: true, async link =>
        {
            if (await Admin.FindWorkspaceAsync(context, link, parsed.GetValue(workspace)!, offerGrant: false, script: null, token).ConfigureAwait(false) is not { } found)
            {
                return ExitCodes.Failure;
            }

            var body = new McpToolApproveBody(parsed.GetValue(server)!, parsed.GetValue(tool)!, found.WorkspaceId, parsed.GetValue(permission), parsed.GetValue(effect));
            McpCatalogBody catalog = await ControlCall.RunAsync<McpToolApproveBody, McpCatalogBody>(context, link, UiMethods.McpToolApprove, body, script, token).ConfigureAwait(false);
            context.Terminal.Write($"approved  {catalog.Server}  {Sanitizer.Clean(body.Tool)}\n");
            WriteCatalog(context, catalog);
            return ExitCodes.Success;
        }, token), token));
        return command;
    }

    internal static Option<string> WorkspaceOption() =>
        new("--workspace") { Description = "The granted workspace the server is started for.", Required = true };

    private static Task<int> RegisterAsync(CliContext context, McpRegisterBody body, ApprovalScript? script, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        McpServerBody registered = await ControlCall.RunAsync<McpRegisterBody, McpServerBody>(context, link, UiMethods.McpAdd, body, script, cancellationToken).ConfigureAwait(false);
        context.Terminal.Write($"registered  {registered.Name}  {registered.Transport}  {registered.IdentityDigest}\n");
        McpSetupCommands.WriteServer(context, registered);
        return ExitCodes.Success;
    }, cancellationToken);
}
