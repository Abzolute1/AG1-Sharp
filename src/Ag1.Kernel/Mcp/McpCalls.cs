using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Mcp;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Mcp;

/// <summary>
/// <c>mcp_search</c> and <c>mcp_call</c>, run by the Kernel over the session's MCP port (P7.4 contracts 4 and 5; plan revision 112,
/// design notes C11). A call without the owner's grant is refused before any operation reaches the server; a
/// granted one is decided from the grant's flags, bound to the server's identity, the tool's metadata and the arguments, and sent
/// once. What a server says is enveloped as its own and taints the session.
/// </summary>
internal sealed class McpCalls(ExecutionScope scope)
{
    /// <summary>The most tools one search lists (contract 5).</summary>
    public const int MaxTools = 16;

    /// <summary>The most characters of a description a search shows (contract 5).</summary>
    public const int MaxDescription = 500;

    /// <summary>What the journal calls a call refused before it reached any server.</summary>
    public const string RefusedKind = "mcp_call.refused";

    private const int MaxSearchBytes = 64 * 1024;

    /// <summary>The operation of a search or a call, as the policy is to see it.</summary>
    public static async Task<OperationRequest> RequestAsync(ExecutionScope scope, ToolCallBlock call, PreparedToolCall prepared, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(prepared);
        using JsonDocument document = JsonDocument.Parse(prepared.ArgsCanonical);
        JsonElement arguments = document.RootElement;
        string? server = Text(arguments, "server");
        if (string.Equals(prepared.Entry.Name, KernelTools.McpSearch, StringComparison.Ordinal))
        {
            ContainmentTier? tier = server is not null && scope.Ports.Mcp is { } servers ? await servers.TierAsync(server, cancellationToken).ConfigureAwait(false) : null;
            // A named http server is read through the egress (C12); its tier is None, and nothing is started for it. A server that runs
            // with the user's full rights is started to be read: that is running a program as the user, asked as a command with full
            // rights is (2026-12-03).
            OperationRequest search = (tier == ContainmentTier.HostControl
                ? Request(scope, call, prepared, ToolEffect.Execute, ContainmentTier.HostControl)
                : Request(scope, call, prepared, ToolEffect.Read, tier is ContainmentTier.Write or ContainmentTier.WriteNet ? tier.Value : ContainmentTier.ReadOnly)) with
            {
                Egress = tier == ContainmentTier.None ? true : null,
            };
            return scope.Ports.Mcp is null ? search with { Refusal = Unavailable() } : search;
        }

        string tool = Text(arguments, "tool") ?? string.Empty;
        McpGrant? grant = scope.Ports.Mcp is { } port && server is not null ? await port.FindAsync(server, tool, cancellationToken).ConfigureAwait(false) : null;
        if (grant is null)
        {
            string why = scope.Ports.Mcp is null
                ? "No MCP server can be reached from this session; nothing was called."
                : $"MCP tool '{tool}' of server '{server}' is not approved by the owner, or is denied; nothing was called. The owner approves it with: ag1s mcp approve {server} {tool} --workspace <dir>";
            return Request(scope, call, prepared, ToolEffect.Read, ContainmentTier.ReadOnly) with
            {
                Kind = RefusedKind,
                Refusal = new ToolException(scope.Ports.Mcp is null ? ErrorCodes.McpServerUnavailable : ErrorCodes.McpToolNotGranted, why),
            };
        }

        // A call to a server that runs as the user is a program run as the user, whatever the tool's own effect (2026-12-03): asked in
        // Standard as a command with full rights is, run in Full access, refused in Locked down.
        bool read = string.Equals(grant.Effect, McpTrustWords.Read, StringComparison.Ordinal) && grant.Tier != ContainmentTier.HostControl;
        ContainmentTier serverTier = grant.Tier == ContainmentTier.None ? ContainmentTier.ReadOnly : grant.Tier;
        return Request(scope, call, prepared, read ? ToolEffect.Read : ToolEffect.Execute, serverTier, grant) with
        {
            CommandDigest = CommandDigest(grant, ArgumentsOf(prepared.ArgsCanonical.Span)),
            McpGrant = grant,
            Egress = string.Equals(grant.Transport, "http", StringComparison.Ordinal) ? true : null,
        };
    }

    /// <summary>The digest a call's approval binds: the server's identity, the tool's metadata and the canonical arguments.</summary>
    public static Sha256Digest CommandDigest(McpGrant grant, ReadOnlySpan<byte> argumentsCanonical)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("arguments", Sha256Digest.Compute(argumentsCanonical).ToString());
            writer.WriteString("identityDigest", grant.IdentityDigest.ToString());
            writer.WriteString("metadataDigest", grant.MetadataDigest.ToString());
            writer.WriteString("server", grant.Server);
            writer.WriteString("tool", grant.Tool);
            writer.WriteEndObject();
        }

        return Sha256Digest.Compute(CanonicalJson.Canonicalize(buffer.WrittenSpan));
    }

    /// <summary>The source a Kernel MCP tool's result is enveloped under, from its receipt; null for any other tool.</summary>
    public static string? EnvelopeSource(string tool, ToolReceipt receipt) =>
        tool is KernelTools.McpSearch or KernelTools.McpCall && receipt.Data.ValueKind == JsonValueKind.Object
        && receipt.Data.TryGetProperty("source", out JsonElement source) && source.GetString() is { } text && text.StartsWith("mcp:", StringComparison.Ordinal)
            ? text
            : null;

    /// <summary>The canonical form of the object a call's <c>arguments</c> text holds, <c>{}</c> when it gives none (the catalog checked it is one).</summary>
    public static byte[] ArgumentsOf(ReadOnlySpan<byte> canonical)
    {
        using JsonDocument document = JsonDocument.Parse(canonical.ToArray());
        return document.RootElement.TryGetProperty("arguments", out JsonElement given) && given.GetString() is { } text
            ? CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(text))
            : "{}"u8.ToArray();
    }

    /// <summary>A search: the servers' catalogs read, filtered and bounded, each server read tainting the session.</summary>
    public async Task<KernelPlan> SearchAsync(OperationRecord operation, JsonElement arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        string? query = Text(arguments, "query");
        IReadOnlyList<McpServerListing> listings = await scope.Ports.Mcp!.SearchAsync(scope.Record.SessionId, scope.Record.WorkspaceId, Text(arguments, "server"), cancellationToken).ConfigureAwait(false);
        var read = listings.Where(static listing => listing.Skipped is null).Select(static listing => listing.Server).ToList();
        string source = read.Count == 1 ? $"mcp:{read[0]}:catalog" : "mcp:catalog";
        string text = Render(listings, query);
        EventPayload[] taint = [.. read.Select(server => new SessionTainted("mcp:" + server, operation.Id))];
        return new KernelPlan(taint, Data(writer =>
        {
            writer.WriteString("source", source);
            writer.WriteString("text", text);
        }));
    }

    /// <summary>
    /// A call, sent once: <c>mcp.called</c> and the taint before the outcome, the response's artifact after it, all in one batch, and a
    /// server in T2 or T3 counted as having changed the workspace.
    /// </summary>
    public async Task<KernelPlan> CallAsync(OperationRecord operation, OperationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(request);
        McpGrant grant = request.McpGrant ?? throw new ToolException(ErrorCodes.McpToolNotGranted, "The call carries no grant; nothing was called.");
        byte[] arguments = ArgumentsOf(request.ArgsCanonical.Span);
        // A failure of the call is settled by the run: a call that may change something is of unknown effect (audit 2026-12-02 K1).
        McpCallResponse response = await scope.Ports.Mcp!.CallAsync(operation.Id, scope.Record.SessionId, scope.Record.WorkspaceId, grant, arguments, cancellationToken).ConfigureAwait(false);

        BlobReference stored = await ReceiptStore.StoreAsync(scope.Ports.Blobs, response.Response).ConfigureAwait(false);
        EventPayload[] events =
        [
            new McpCalled(operation.Id, grant.Server, grant.Tool, grant.IdentityDigest, grant.MetadataDigest, Sha256Digest.Compute(arguments), response.ResponseSha256, response.IsError),
            new SessionTainted("mcp:" + grant.Server, operation.Id),
        ];
        // The server's words, every content kind on purpose, or its JSON-RPC error's code and message (audit 2026-12-02 T10).
        string text = response.ErrorCode is { } code ? McpContent.Error(code, response.ErrorMessage ?? string.Empty) : McpContent.Text(response.Result);
        JsonElement result = Data(writer =>
        {
            writer.WriteString("source", "mcp:" + grant.Server);
            writer.WriteString("text", text);
            writer.WriteBoolean("isError", response.IsError);
        });
        return new KernelPlan(events, result)
        {
            Failure = response.IsError ? new ToolException(ErrorCodes.McpServerError, $"MCP tool '{grant.Tool}' of server '{grant.Server}' answered with an error.") : null,
            // The response is an output of the settled operation, so it is recorded after the outcome, in its batch.
            AfterOutcome = grant.Tier is ContainmentTier.Write or ContainmentTier.WriteNet or ContainmentTier.HostControl
                ? [ResponseArtifact(stored, operation), new SessionWorkspaceMutated(operation.Id)]
                : [ResponseArtifact(stored, operation)],
        };
    }

    /// <summary>The response's bytes, stored as <paramref name="stored"/>, as an output of <paramref name="operation"/>.</summary>
    private ArtifactRecorded ResponseArtifact(BlobReference stored, OperationRecord operation) =>
        new(ArtifactId.New(scope.Ports.Ids), ArtifactKind.Output, stored.Digest, stored.Size, KernelTools.McpCall, operation.Id, Selector: "mcp.response");

    private static OperationRequest Request(ExecutionScope scope, ToolCallBlock call, PreparedToolCall prepared, ToolEffect effect, ContainmentTier tier, McpGrant? grant = null) => new(
        prepared.Entry.Name,
        prepared.Entry,
        call.Id,
        prepared.ArgsCanonical,
        effect,
        tier,
        MutatesWorkspace: false,
        prepared.TimeoutMs,
        prepared.RuleArguments,
        Target: null,
        () => grant is null ? scope.Ports.Catalog.Describe(prepared, scope.Environment, preview: null) : [.. scope.Ports.Catalog.Describe(prepared, scope.Environment, preview: null), .. Details(grant)]);

    private static IReadOnlyList<ApprovalField> Details(McpGrant grant) =>
    [
        new("Effect", grant.Effect, Detail: true),
        new("Permission", grant.Permission, Detail: true),
        new("Server identity", grant.IdentityDigest.ToString(), Detail: true),
        new("Metadata digest", grant.MetadataDigest.ToString(), Detail: true),
    ];

    private static ToolException Unavailable() => new(ErrorCodes.McpServerUnavailable, "No MCP server can be reached from this session; nothing was searched.");

    /// <summary>The search's text: each server with its callable tools, at most 16 and 64 KiB, descriptions cut to 500 characters.</summary>
    private static string Render(IReadOnlyList<McpServerListing> listings, string? query)
    {
        var text = new StringBuilder("MCP tools, in their servers' own words (untrusted):\n");
        int shown = 0;
        int omitted = 0;
        foreach (McpServerListing listing in listings)
        {
            if (listing.Skipped is { } skipped)
            {
                text.Append("server ").Append(listing.Server).Append(": not read, because ").Append(skipped).Append('\n');
                continue;
            }

            IEnumerable<McpCallableTool> matching = listing.Tools.Where(tool => query is null
                || tool.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || (tool.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
            text.Append("server ").Append(listing.Server).Append(listing.Tier == ContainmentTier.None ? " (HTTP)" : " (T" + ((int)listing.Tier).ToString(CultureInfo.InvariantCulture) + ")");
            if (listing.Cached)
            {
                text.Append(", as it listed its tools last");
            }

            if (listing.Awaiting > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $"; {listing.Awaiting} more await the owner's approval");
            }

            if (listing.Refused > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $"; {listing.Refused} are refused for their name or size");
            }

            text.Append('\n');
            foreach (McpCallableTool tool in matching)
            {
                string description = Cut(tool.Description ?? string.Empty);
                string entry = $"- {tool.Name}  [{tool.Effect}, {tool.Permission}]  {description}\n  schema: {tool.InputSchema}\n";
                if (shown == MaxTools || Encoding.UTF8.GetByteCount(text.ToString()) + Encoding.UTF8.GetByteCount(entry) > MaxSearchBytes - 512)
                {
                    omitted++;
                    continue;
                }

                text.Append(entry);
                shown++;
            }
        }

        if (omitted > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"{omitted} more tools match and are not shown: give query or server to narrow the search.\n");
        }

        if (shown == 0 && omitted == 0)
        {
            text.Append("No tool can be called. The owner approves one with: ag1s mcp approve <server> <tool> --workspace <dir>\n");
        }

        return text.ToString();
    }

    /// <summary>
    /// A description as one line of at most 500 characters: its line breaks and every other control character made spaces, so that
    /// a server's words stay on their tool's line and cannot draw a line of their own (audit 2026-12-02, item 6).
    /// </summary>
    internal static string Cut(string description)
    {
        string line = string.Create(description.Length, description, static (span, text) =>
        {
            for (int at = 0; at < text.Length; at++)
            {
                char c = text[at];
                span[at] = char.IsControl(c) || c is '\u2028' or '\u2029' or '\u0085' ? ' ' : c;
            }
        });
        return line.Length <= MaxDescription ? line : string.Concat(line.AsSpan(0, MaxDescription - 1), "…");
    }

    private static JsonElement Data(Action<Utf8JsonWriter> members)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            members(writer);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    private static string? Text(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
