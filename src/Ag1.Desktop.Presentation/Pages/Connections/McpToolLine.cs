using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>One tool of an MCP server as Connections → MCP servers lists it: its name and how it stands, in words.</summary>
/// <param name="Name">The tool's name, as the server gives it.</param>
/// <param name="Words">How it stands: approved and how it runs, waiting for approval, changed, or refused.</param>
/// <param name="Ready">Whether the agent may use it now.</param>
/// <param name="Approvable">Whether it waits for the owner's approval, which the page asks for in the app (2026-12-03).</param>
public sealed record McpToolLine(string Name, string Words, bool Ready, bool Approvable = false)
{
    /// <summary>The automation id of its Approve button, under its server's row's id.</summary>
    public string ApproveId(string server) => "mcp.server." + server + ".approve." + Name;

    private const string Changed = "Changed since you approved it, so it waits for your approval again";

    /// <summary>A tool as <c>mcp.list</c> holds it: approved, or changed since it was.</summary>
    public static McpToolLine Of(McpToolBody tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return tool.Approved
            ? new McpToolLine(tool.Name, "Approved, " + Runs(tool.Permission), !string.Equals(tool.Permission, "deny", StringComparison.Ordinal))
            : new McpToolLine(tool.Name, Changed, Ready: false, Approvable: true);
    }

    /// <summary>A tool as a test listed it.</summary>
    public static McpToolLine Of(McpCatalogToolBody tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return tool.State switch
        {
            "approved" => new McpToolLine(tool.Name, "Approved, " + Runs(tool.Permission), !string.Equals(tool.Permission, "deny", StringComparison.Ordinal)),
            "drifted" => new McpToolLine(tool.Name, Changed, Ready: false, Approvable: true),
            "refused" => new McpToolLine(tool.Name, "Cannot be used: its name or description is too long or not allowed", Ready: false),
            _ => new McpToolLine(tool.Name, "Waiting for your approval", Ready: false, Approvable: true),
        };
    }

    private static string Runs(string? permission) => permission switch
    {
        "allow" => "runs without asking",
        "deny" => "never runs",
        _ => "asks you each time",
    };
}
