using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Host.Control;
using Ag1.Journal;
using Ag1.Journal.Rows;
using Ag1.Mcp;
using Ag1.Mcp.Trust;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Mcp;

/// <summary>
/// What the journal holds of the registered servers, and what is recorded of them (P7.4 contracts 3 and 4; plan revisions 111 and
/// 112, design notes C10, C11; audit 2026-12-02 T3, item 6): a server registered and enabled, its definition read
/// back under its identity digest; an executable found other than registered, which disables it; the tools a listing found, each
/// approved tool listed under another digest recorded as drifted, and a tool whose name, description or schema is beyond what
/// AG1 Sharp takes refused.
/// </summary>
internal sealed class McpRegistry(HostControl control, JournalReader reader)
{
    /// <summary>The most characters of a tool's description that are taken (8 KiB); a longer one is refused, never cut.</summary>
    public const int MaxDescriptionChars = 8 * 1024;

    /// <summary>The most bytes of a tool's input schema that are taken (32 KiB).</summary>
    public const int MaxSchemaBytes = 32 * 1024;

    /// <summary>The journal's reader.</summary>
    public JournalReader Reader => reader;

    /// <summary>Told a server's name and what changed of it (<see cref="Contracts.Ipc.McpChanges"/>) whenever one changes (2026-12-03).</summary>
    public Action<string, string>? Changed { get; set; }

    /// <summary>
    /// Whether the owner turned a server off without removing it (2026-12-03): a session neither offers nor starts it; the owner may
    /// still test it. Nothing is off until the Host is given its switches.
    /// </summary>
    public Func<string, bool> IsOff { get; set; } = static _ => false;

    /// <summary>What a session is told of a server that is turned off.</summary>
    public static McpException Off(string server) =>
        new(ErrorCodes.McpServerOff, $"MCP server '{server}' is turned off by the owner; nothing was started or called.");

    /// <summary>Tells <see cref="Changed"/> that <paramref name="change"/> happened to <paramref name="server"/>.</summary>
    public void Notify(string server, string change) => Changed?.Invoke(server, change);

    /// <summary>The server <paramref name="name"/>, registered and enabled, and its definition.</summary>
    /// <exception cref="McpException">It is not, or its stored definition cannot be read under its identity digest.</exception>
    public async Task<(McpServerRow Server, McpServerDefinition Definition)> ServerAsync(string name, CancellationToken cancellationToken)
    {
        IReadOnlyList<McpServerRow> servers = await reader.ListMcpServersAsync(cancellationToken).ConfigureAwait(false);
        McpServerRow server = servers.FirstOrDefault(row => string.Equals(row.Name, name, StringComparison.Ordinal)) is { Enabled: true } enabled
            ? enabled
            : throw Unavailable($"MCP server '{name}' is not registered and enabled. The owner adds it with: ag1s mcp add");
        return (server, DefinitionOf(server));
    }

    /// <summary>The definition <paramref name="server"/> stored, checked against its identity digest.</summary>
    /// <exception cref="McpException">It cannot be read, or is not the one its digest names.</exception>
    public static McpServerDefinition DefinitionOf(McpServerRow server)
    {
        ArgumentNullException.ThrowIfNull(server);
        McpServerDefinition definition;
        try
        {
            definition = McpDefinitionReader.Parse(server.Definition);
        }
        catch (FormatException unreadable)
        {
            throw new McpException(ErrorCodes.McpServerUnavailable, $"MCP server '{server.Name}''s stored definition could not be read: {unreadable.Message}", unreadable);
        }

        return definition.IdentityDigest() == server.IdentityDigest
            ? definition
            : throw Unavailable($"MCP server '{server.Name}''s stored definition is not the one its identity digest names.");
    }

    /// <summary>Disables the server whose executable is now <paramref name="actual"/>, and the refusal to throw.</summary>
    public async Task<McpException> DriftedAsync(McpStdioDefinition stdio, Sha256Digest actual, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stdio);
        await control.AppendAsync(StreamId.Policy, [new McpServerDrifted(stdio.Name, stdio.ExecutableSha256, actual)], cancellationToken).ConfigureAwait(false);
        Notify(stdio.Name, Contracts.Ipc.McpChanges.State);
        return new McpException(
            ErrorCodes.McpServerDrifted,
            $"MCP server '{stdio.Name}''s executable is not the one registered (registered {stdio.ExecutableSha256}, found {actual}); it is disabled until it is registered again.");
    }

    /// <summary>
    /// Records every approved tool listed under another digest as drifted, in one batch, and answers how each listed tool stands.
    /// A tool refused for its size or its name is never approved or called, whatever the journal holds of it.
    /// </summary>
    public async Task<IReadOnlyList<McpListedTool>> DriftAsync(string server, IReadOnlyList<McpToolDefinition> listed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listed);
        Dictionary<string, McpToolRow> rows = (await reader.ListMcpToolsAsync(cancellationToken).ConfigureAwait(false))
            .Where(row => string.Equals(row.Server, server, StringComparison.Ordinal))
            .ToDictionary(static row => row.Tool, StringComparer.Ordinal);
        var drifts = new List<EventPayload>();
        var tools = new List<McpListedTool>(listed.Count);
        foreach (McpToolDefinition tool in listed)
        {
            Sha256Digest digest = McpToolDigest.Of(tool);
            McpToolRow? row = rows.GetValueOrDefault(tool.Name);
            if (row is { Approved: true } && row.MetadataDigest != digest)
            {
                drifts.Add(new McpToolDrifted(server, tool.Name, row.MetadataDigest, digest));
            }

            McpToolState state = RefusalOf(tool) is not null ? McpToolState.Refused
                : row is null ? McpToolState.Unapproved
                : row.Approved && row.MetadataDigest == digest ? McpToolState.Approved
                : McpToolState.Drifted;
            tools.Add(new McpListedTool(tool, digest, state, state == McpToolState.Approved ? row : null));
        }

        if (drifts.Count > 0)
        {
            await control.AppendAsync(StreamId.Policy, drifts, cancellationToken).ConfigureAwait(false);
            Notify(server, Contracts.Ipc.McpChanges.State);
        }

        return tools;
    }

    /// <summary>
    /// Why a listed tool is not taken, or null when it is (audit 2026-12-02, item 6): a name outside the characters the
    /// specification of 2025-11-25 recommends (letters, digits, <c>_</c>, <c>-</c>, <c>.</c>), so that a name can never carry a line
    /// or a mark of its own into what the model reads; a description over 8 KiB; a schema over 32 KiB.
    /// </summary>
    public static string? RefusalOf(McpToolDefinition tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (!tool.Name.All(static c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
        {
            return "its name holds characters other than letters, digits, _, - and .";
        }

        if (tool.Description is { Length: > MaxDescriptionChars })
        {
            return "its description is longer than 8 KiB";
        }

        return tool.InputSchema.GetRawText().Length > MaxSchemaBytes ? "its input schema is larger than 32 KiB" : null;
    }

    private static McpException Unavailable(string why) => new(ErrorCodes.McpServerUnavailable, why);
}
