using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Mcp;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// A session's MCP servers as a test scripts them (plan revision 112, design notes C11): the grants it holds, the
/// listings it answers, and the answer of each call, with every call it was asked to make kept in order.
/// </summary>
internal sealed class ScriptedMcpServers : IMcpServers
{
    private readonly List<(OperationId Operation, McpGrant Grant, string Arguments)> _calls = [];

    /// <summary>The grants, by server and tool.</summary>
    public Dictionary<(string Server, string Tool), McpGrant> Grants { get; } = [];

    /// <summary>What a search answers.</summary>
    public List<McpServerListing> Listings { get; } = [];

    /// <summary>What a call answers, or throws.</summary>
    public Func<McpGrant, string, McpCallResponse> Answer { get; set; } = static (_, arguments) => Text("echo: " + arguments);

    /// <summary>Every call asked for, in order, with its canonical arguments.</summary>
    public IReadOnlyList<(OperationId Operation, McpGrant Grant, string Arguments)> Calls => _calls;

    /// <summary>A grant of <paramref name="tool"/> of <paramref name="server"/>, added to <see cref="Grants"/>.</summary>
    public McpGrant Grant(string server, string tool, string permission, string effect, ContainmentTier tier = ContainmentTier.ReadOnly, string transport = "stdio")
    {
        var grant = new McpGrant(server, tool, Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes("identity of " + server)), Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes("metadata of " + tool)), permission, effect, transport, tier);
        Grants[(server, tool)] = grant;
        return grant;
    }

    /// <summary>A successful answer whose content is one text item.</summary>
    public static McpCallResponse Text(string text, bool isError = false)
    {
        string result = "\"" + System.Text.Json.JsonEncodedText.Encode(text, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";
        string json = "{\"content\":[{\"type\":\"text\",\"text\":" + result + "}]" + (isError ? ",\"isError\":true" : string.Empty) + "}";
        return new McpCallResponse(json, isError, System.Text.Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":3,\"result\":" + json + "}"));
    }

    /// <inheritdoc/>
    public ValueTask<McpGrant?> FindAsync(string server, string tool, CancellationToken cancellationToken) => ValueTask.FromResult(Grants.GetValueOrDefault((server, tool)));

    /// <inheritdoc/>
    public ValueTask<ContainmentTier?> TierAsync(string server, CancellationToken cancellationToken) =>
        ValueTask.FromResult<ContainmentTier?>(Listings.FirstOrDefault(listing => string.Equals(listing.Server, server, StringComparison.Ordinal))?.Tier);

    /// <inheritdoc/>
    public Task<IReadOnlyList<McpServerListing>> SearchAsync(SessionId sessionId, WorkspaceId workspaceId, string? server, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<McpServerListing>>([.. Listings.Where(listing => server is null || string.Equals(listing.Server, server, StringComparison.Ordinal))]);

    /// <inheritdoc/>
    public Task<McpCallResponse> CallAsync(OperationId operationId, SessionId sessionId, WorkspaceId workspaceId, McpGrant grant, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        string text = System.Text.Encoding.UTF8.GetString(arguments.Span);
        _calls.Add((operationId, grant, text));
        return Task.FromResult(Answer(grant, text));
    }
}
