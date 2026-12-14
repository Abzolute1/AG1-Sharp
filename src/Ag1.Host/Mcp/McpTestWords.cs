using System.Globalization;
using System.Text;
using Ag1.Contracts.Ipc;

namespace Ag1.Host.Mcp;

/// <summary>A server's test as a person reads it, and as <c>mcp.test</c> answers it (audit 2026-12-02, item 7).</summary>
internal static class McpTestWords
{
    /// <summary>The answer of <c>mcp.test</c>.</summary>
    public static McpTestResultBody Body(McpTestReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new McpTestResultBody(
            report.Name,
            report.Failure is null,
            Summary(report),
            [.. report.Tools.Select(static tool => new McpCatalogToolBody(tool.Definition.Name, tool.Definition.Description, tool.Definition.InputSchema.GetRawText(), tool.MetadataDigest.ToString(), StateName(tool.State), tool.Approval?.Permission, tool.Approval?.Effect))],
            (long)report.StartTime.TotalMilliseconds,
            (long)report.ListTime.TotalMilliseconds,
            report.Stderr,
            report.FailedAt,
            report.Failure?.Code.Value,
            report.Server?.Revision,
            report.Server?.Name,
            report.Server?.Version);
    }

    /// <summary>How a listed tool stands, in the words of the IPC.</summary>
    public static string StateName(McpToolState state) => state switch
    {
        McpToolState.Approved => "approved",
        McpToolState.Drifted => "drifted",
        McpToolState.Refused => "refused",
        _ => "unapproved",
    };

    private static string Summary(McpTestReport report)
    {
        var text = new StringBuilder();
        if (report.Definition is { } definition)
        {
            text.Append("It runs ").Append(McpWords.Runs(definition)).Append(". ");
        }

        if (report.Failure is { } failure)
        {
            return text.Append(CultureInfo.InvariantCulture, $"It failed at {report.FailedAt}: {failure.Message} ({failure.Code.Value})").ToString();
        }

        int approved = report.Tools.Count(static tool => tool.State == McpToolState.Approved);
        int refused = report.Tools.Count(static tool => tool.State == McpToolState.Refused);
        text.Append(CultureInfo.InvariantCulture, $"It started and answered the handshake in {report.StartTime.TotalSeconds:0.##} s, speaking revision {report.Server?.Revision}, ");
        text.Append(CultureInfo.InvariantCulture, $"and listed {report.Tools.Count} tools in {report.ListTime.TotalSeconds:0.##} s: {approved} approved");
        if (refused > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $", {refused} refused for their name or size");
        }

        text.Append(CultureInfo.InvariantCulture, $", {report.Tools.Count - approved - refused} waiting for your approval.");
        return text.ToString();
    }
}
