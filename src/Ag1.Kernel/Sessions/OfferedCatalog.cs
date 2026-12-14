using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The catalog a session is offered when some of its tools have nothing to work with (plan revision 112, design notes
/// C11): <c>mcp_search</c> and <c>mcp_call</c> while no MCP server is registered and enabled, and <c>github</c> while the vault holds
/// no token (plan revision 114, C13). A tool held back is not shown to the
/// model and is refused as unknown, as a subagent's are; the tools offered, and so every request, are those of a catalog without it.
/// </summary>
internal sealed class OfferedCatalog : IToolCatalog
{
    private readonly IToolCatalog _inner;
    private readonly HashSet<string> _withheld;

    private OfferedCatalog(IToolCatalog inner, IEnumerable<string> withheld)
    {
        _inner = inner;
        _withheld = new HashSet<string>(withheld, StringComparer.Ordinal);
        Entries = [.. inner.Entries.Where(entry => !_withheld.Contains(entry.Name))];
    }

    /// <summary>The tools the MCP servers serve, held back while none is registered and enabled.</summary>
    public static IReadOnlyList<string> McpTools { get; } = ["mcp_search", "mcp_call"];

    /// <inheritdoc/>
    public IReadOnlyList<ToolCatalogEntry> Entries { get; }

    /// <summary><paramref name="inner"/> without <paramref name="withheld"/>.</summary>
    public static IToolCatalog Without(IToolCatalog inner, IReadOnlyList<string> withheld) => new OfferedCatalog(inner, withheld);

    /// <summary>The tool held back while the session has no GitHub token (plan revision 114, C13; AC-7.10).</summary>
    public static IReadOnlyList<string> GitHubTools { get; } = ["github"];

    /// <summary>
    /// The tools held back while no desktop app shows the session's previews (P9.0, plan revision 167): <c>preview</c>, and <c>mockup</c>,
    /// which shows its mockups in the same pane (2026-12-10).
    /// </summary>
    public static IReadOnlyList<string> PreviewTools { get; } = ["preview", "mockup"];

    /// <summary>
    /// <paramref name="ports"/> with the catalog a session of them is offered: without the MCP tools when it has no MCP servers, and
    /// without <c>github</c> when it has no token, and without <c>preview</c> when no desktop app shows its previews.
    /// </summary>
    public static KernelPorts For(KernelPorts ports)
    {
        if (ports.Catalog is OfferedCatalog)
        {
            return ports;
        }

        string[] withheld = [.. ports.Mcp is null ? McpTools : [], .. ports.GitHub is null ? GitHubTools : [], .. ports.Preview is null ? PreviewTools : []];
        return withheld.Length == 0 ? ports : ports with { Catalog = Without(ports.Catalog, withheld) };
    }

    /// <inheritdoc/>
    public bool TryPrepare(string tool, JsonElement arguments, [NotNullWhen(true)] out PreparedToolCall? call, [NotNullWhen(false)] out ToolFailure? failure)
    {
        string offered = "The tools are: " + string.Join(", ", Entries.Select(static entry => entry.Name)) + ".";
        if (!_withheld.Contains(tool))
        {
            if (_inner.TryPrepare(tool, arguments, out call, out failure))
            {
                return true;
            }

            // An unknown tool is answered as the catalog answers it, naming only the tools this session is offered.
            string all = "The tools are: " + string.Join(", ", _inner.Entries.Select(static entry => entry.Name)) + ".";
            failure = string.Equals(failure.Code, ErrorCodes.ToolUnknown.Value, StringComparison.Ordinal) ? failure with { Message = failure.Message.Replace(all, offered, StringComparison.Ordinal) } : failure;
            return false;
        }

        call = null;
        failure = new ToolFailure(ErrorCodes.ToolUnknown.Value, ErrorCodes.ToolUnknown.Class, $"'{tool}' is not a tool. {offered}");
        return false;
    }

    /// <inheritdoc/>
    public IToolCatalog ForWorkspace(string workspaceRoot) => new OfferedCatalog(_inner.ForWorkspace(workspaceRoot), _withheld);

    /// <inheritdoc/>
    public Sha256Digest? CommandDigest(PreparedToolCall call, ToolHostEnvironment environment) => _inner.CommandDigest(call, environment);

    /// <inheritdoc/>
    public IReadOnlyList<ApprovalField> Describe(PreparedToolCall call, ToolHostEnvironment environment, string? preview) => _inner.Describe(call, environment, preview);

    /// <inheritdoc/>
    public string Render(ToolReceipt receipt, Sha256Digest resultDigest) => _inner.Render(receipt, resultDigest);

    /// <inheritdoc/>
    public ResultSource? SourceOf(ToolReceipt receipt) => _inner.SourceOf(receipt);

    /// <inheritdoc/>
    public IReadOnlyList<WebPageSource> WebSourcesOf(ToolReceipt receipt) => _inner.WebSourcesOf(receipt);

    /// <inheritdoc/>
    public ToolLevel? LevelOf(ToolReceipt receipt) => _inner.LevelOf(receipt);
}
