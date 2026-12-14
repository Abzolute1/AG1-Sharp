using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Mcp;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Host.Mcp;
using Ag1.Host.Pipes;
using Ag1.Journal;
using Ag1.Kernel.Sessions;
using Ag1.Mcp.Trust;

namespace Ag1.Host.Control;

/// <summary>
/// Registering an MCP server, asked of the owner who sent it in the approval dialog (P7.4 contract 3; plan revision 110,
/// design notes C9). The question shows the server's name and transport, and under Details all the rest of its
/// definition, the vault by reference only. Its digest is bound to the definition's identity digest; when approved, the
/// approval's consumption and <c>mcp.server_registered</c> are one batch on the policy stream.
/// </summary>
internal sealed class McpRequests(HostControl control, JournalReader reader)
{
    /// <summary>Asks, then registers <paramref name="definition"/>.</summary>
    public async Task RegisterAsync(ClientConnection from, McpServerDefinition definition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        byte[] canonical = definition.Canonical();
        Sha256Digest identity = Sha256Digest.Compute(canonical);
        PolicyDocument policy = await PolicyStore.ReadAsync(reader, cancellationToken).ConfigureAwait(false);
        var action = new ControlAction(ApprovalSubjects.McpRegister, StreamId.Policy, ControlDigests.Mcp(ApprovalSubjects.McpRegister, definition.Name, identity), policy.Revision, Fields(definition, identity));
        ControlConsumption approved = await control.AskAsync(from, action, cancellationToken).ConfigureAwait(false);
        try
        {
            await control.AppendAsync(
                StreamId.Policy,
                [new ApprovalControlConsumed(approved.ApprovalId, approved.ActionDigest), new McpServerRegistered(definition.Name, Encoding.UTF8.GetString(canonical), identity)],
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException)
        {
            await control.AbandonAsync(action.Stream, approved, VoidReason.OperationCancelled).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Removes <paramref name="server"/> (audit 2026-12-02, item 7): it is disabled, as a drift disables it, so that nothing starts it
    /// again until it is added again. A removal only takes authority away, so it asks nothing. The journal has no event of its own
    /// for it yet: <c>mcp.server_drifted</c> records it, its found digest that of the words <c>removed by the owner</c>.
    /// </summary>
    public async Task RemoveAsync(string server, CancellationToken cancellationToken)
    {
        Ag1.Journal.Rows.McpServerRow row = (await reader.ListMcpServersAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(found => string.Equals(found.Name, server, StringComparison.Ordinal)) is { Enabled: true } enabled
            ? enabled
            : throw new Ag1.Mcp.McpException(ErrorCodes.McpServerUnavailable, $"MCP server '{server}' is not registered and enabled; nothing was removed.");
        Sha256Digest registered = McpRegistry.DefinitionOf(row) is McpStdioDefinition stdio ? stdio.ExecutableSha256 : row.IdentityDigest;
        await control.AppendAsync(StreamId.Policy, [new McpServerDrifted(server, registered, RemovedDigest)], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The digest a removal records as found: that of the words <c>removed by the owner</c>.</summary>
    public static Sha256Digest RemovedDigest { get; } = Sha256Digest.Compute("removed by the owner"u8);

    /// <summary>
    /// Asks about approving <paramref name="tool"/> of the server <paramref name="read"/> just listed, with
    /// <paramref name="permission"/> and <paramref name="effect"/>, then records it (plan revision 111, design notes
    /// C10). The question is bound to the tool's metadata digest and its trust, so what is approved is what was shown.
    /// </summary>
    public async Task ApproveToolAsync(ClientConnection from, McpCatalogRead read, McpListedTool tool, string permission, string effect, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(tool);
        string server = read.Definition.Name;
        Sha256Digest trust = ControlDigests.McpToolTrust(tool.Definition.Name, tool.MetadataDigest, permission, effect);
        PolicyDocument policy = await PolicyStore.ReadAsync(reader, cancellationToken).ConfigureAwait(false);
        var action = new ControlAction(ApprovalSubjects.McpTool, StreamId.Policy, ControlDigests.Mcp(ApprovalSubjects.McpTool, server, trust), policy.Revision, ToolFields(read, tool, permission, effect));
        ControlConsumption approved = await control.AskAsync(from, action, cancellationToken).ConfigureAwait(false);
        try
        {
            await control.AppendAsync(
                StreamId.Policy,
                [new ApprovalControlConsumed(approved.ApprovalId, approved.ActionDigest), new McpToolApproved(server, tool.Definition.Name, tool.MetadataDigest, permission, effect)],
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException)
        {
            await control.AbandonAsync(action.Stream, approved, VoidReason.OperationCancelled).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// What a tool's question shows: the server, the tool, its permission and its effect; under Details the server's own words,
    /// the schema and the digests. The server's text is never a field (D-P6-27).
    /// </summary>
    internal static IReadOnlyList<ApprovalField> ToolFields(McpCatalogRead read, McpListedTool tool, string permission, string effect)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(tool);
        string always = effect is McpTrustWords.Unknown or McpTrustWords.Consequential ? "; every call still asks" : string.Empty;
        return
        [
            new("Server", read.Definition.Name),
            new("Tool", tool.Definition.Name),
            new("Permission", permission),
            new("Effect", effect + always),
            new("Description (the server's own words)", tool.Definition.Description ?? "(none)", Detail: true),
            new("Input schema", tool.Definition.InputSchema.GetRawText(), Detail: true),
            new("Metadata digest", tool.MetadataDigest.ToString(), Detail: true),
            new("Server identity", read.IdentityDigest.ToString(), Detail: true),
        ];
    }

    /// <summary>What the question shows: the name and transport, then the rest of the definition under Details.</summary>
    internal static IReadOnlyList<ApprovalField> Fields(McpServerDefinition definition, Sha256Digest identity)
    {
        var fields = new List<ApprovalField> { new("Server", definition.Name) };
        switch (definition)
        {
            case McpStdioDefinition stdio:
                bool full = stdio.Tier == Domain.Containment.ContainmentTier.HostControl;
                fields.Add(new("Transport", full
                    ? "stdio: a program the Host starts with your full rights, not in a sandbox"
                    : "stdio: a program the Host starts contained, in tier T" + ((int)stdio.Tier).ToString(CultureInfo.InvariantCulture)));
                if (full)
                {
                    // The risk in one line, before anything else of it (2026-12-03).
                    fields.Add(new("Risk", "It runs as you: it can read and change all your files, use the internet and act with your accounts on this PC."));
                }

                fields.Add(new("Runs", McpWords.Runs(stdio)));
                fields.Add(new("Executable", stdio.Executable, Detail: true));
                fields.Add(new("Executable SHA-256", stdio.ExecutableSha256.ToString(), Detail: true));
                for (int at = 0; at < stdio.Arguments.Count; at++)
                {
                    fields.Add(new(string.Create(CultureInfo.InvariantCulture, $"Argument {at + 1}"), stdio.Arguments[at], Detail: true));
                }

                foreach (KeyValuePair<string, string> variable in stdio.Variables.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
                {
                    fields.Add(new("Variable " + variable.Key, "from the vault: " + variable.Value, Detail: true));
                }

                foreach (KeyValuePair<string, string> variable in (stdio.Environment ?? new Dictionary<string, string>(StringComparer.Ordinal)).OrderBy(static pair => pair.Key, StringComparer.Ordinal))
                {
                    fields.Add(new("Variable " + variable.Key, variable.Value, Detail: true));
                }

                fields.Add(new("Working directory", full ? "the session's own folder in AG1 Sharp's data directory" : "the session's scratch directory", Detail: true));
                int plain = stdio.Environment?.Count ?? 0;
                fields.Add(new(
                    "Environment",
                    stdio.Variables.Count + plain == 0 ? "nothing beyond the containment's own block"
                        : plain == 0 ? "the containment's own block and only the variables above, their values from the vault"
                        : "the containment's own block and only the variables above, the secret ones from the vault",
                    Detail: true));
                break;
            case McpHttpDefinition http:
                fields.Add(new("Transport", "http: reached through the Host's egress, by https only"));
                fields.Add(new("Endpoint", http.Endpoint.AbsoluteUri, Detail: true));
                foreach (Ag1.Domain.Providers.SecretHeader header in http.Headers)
                {
                    fields.Add(new("Header " + header.Name, "from the vault: " + header.SecretRef + (header.Prefix.Length > 0 ? ", after \"" + header.Prefix + "\"" : string.Empty), Detail: true));
                }

                break;
            default:
                throw new ArgumentException("An MCP server is stdio or http.", nameof(definition));
        }

        fields.Add(new("Lifecycle", definition.Life.Describe(), Detail: true));
        fields.Add(new("Identity", identity.ToString(), Detail: true));
        return fields;
    }
}
