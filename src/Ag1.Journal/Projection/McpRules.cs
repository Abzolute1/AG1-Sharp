using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Mcp;
using Ag1.Domain.Primitives;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The projection rules of MCP servers and their tools on the policy stream (journal schema 9; P7.4 contracts 3, 4 and 10; plan
/// revision 109, design notes C8). A registration's definition must be canonical and its digest its SHA-256; a
/// drift or an approval must find what it changes as it says.
/// </summary>
internal static class McpRules
{
    /// <summary>Whether <paramref name="payload"/> is one of the MCP events.</summary>
    public static bool Handles(EventPayload payload) => payload is McpServerRegistered or McpServerDrifted or McpToolApproved or McpToolDrifted;

    /// <summary>Applies one MCP event; returns the host-control subject it pays for, or null for a drift, which no approval pays for.</summary>
    public static string? Apply(EventPayload payload, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case McpServerRegistered registered:
                Register(registered, context, tables);
                return ApprovalSubjects.McpRegister;
            case McpServerDrifted drifted:
                if (drifted.ExpectedSha256 == drifted.ActualSha256)
                {
                    throw Reject.InvalidPayload("A server's drift names two different executables.");
                }

                if (!tables.Mcp.TryDisable(drifted.Name, context.Seq))
                {
                    throw Reject.Precondition($"MCP server '{drifted.Name}' is not registered and enabled.");
                }

                return null;
            case McpToolApproved approved:
                Approve(approved, context, tables);
                return ApprovalSubjects.McpTool;
            case McpToolDrifted drifted:
                Drift(drifted, context, tables);
                return null;
            default:
                throw Reject.Precondition($"'{EventRegistry.DescriptorOf(payload).Type}' is not an MCP event.");
        }
    }

    /// <summary>
    /// <c>mcp.called</c> (plan revision 112, C11): the session's record of a call, which must belong to one of its operations that
    /// has started and not yet ended. It changes no table.
    /// </summary>
    public static void Called(McpCalled called, Rows.SessionRow session, JournalTables tables)
    {
        if (!McpNames.IsServerName(called.Server) || !McpNames.IsToolName(called.Tool))
        {
            throw Reject.InvalidPayload("A call names an MCP server and one of its tools.");
        }

        if (OperationRules.Load(called.OperationId, session, tables).State != Ag1.Domain.StateMachines.OperationState.Started)
        {
            throw Reject.Precondition($"Operation {called.OperationId} is not running, so it called nothing.");
        }
    }

    private static void Register(McpServerRegistered registered, in EventContext context, JournalTables tables)
    {
        if (!McpNames.IsServerName(registered.Name))
        {
            throw Reject.InvalidPayload("An MCP server's name is a lower-case letter, then up to 31 lower-case letters, digits, underscores or hyphens.");
        }

        byte[] definition = Encoding.UTF8.GetBytes(registered.Definition);
        if (!CanonicalJson.IsCanonical(definition))
        {
            throw Reject.InvalidPayload("An MCP server's definition is stored in canonical JSON.");
        }

        if (Sha256Digest.Compute(definition) != registered.IdentityDigest)
        {
            throw Reject.InvalidPayload("An MCP server's identity digest is the SHA-256 of its definition.");
        }

        using JsonDocument document = JsonDocument.Parse(definition);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("name", out JsonElement name) || name.ValueKind != JsonValueKind.String || !name.ValueEquals(registered.Name)
            || !root.TryGetProperty("transport", out JsonElement transport) || transport.ValueKind != JsonValueKind.String || transport.GetString() is not ("stdio" or "http"))
        {
            throw Reject.InvalidPayload("An MCP server's definition names the server and a transport of stdio or http.");
        }

        tables.Mcp.Register(registered.Name, transport.GetString()!, registered.Definition, registered.IdentityDigest, context.Seq);
    }

    private static void Approve(McpToolApproved approved, in EventContext context, JournalTables tables)
    {
        if (tables.Mcp.FindServer(approved.Server) is not { Enabled: true })
        {
            throw Reject.Precondition($"MCP server '{approved.Server}' is not registered and enabled.");
        }

        if (!McpNames.IsToolName(approved.Tool) || !McpTrustWords.IsPermission(approved.Permission) || !McpTrustWords.IsEffect(approved.Effect))
        {
            throw Reject.InvalidPayload("A tool's approval names the tool, a permission of ask, allow or deny, and an effect of read, write, unknown or consequential.");
        }

        tables.Mcp.Approve(approved.Server, approved.Tool, approved.MetadataDigest, approved.Permission, approved.Effect, context.Seq);
    }

    private static void Drift(McpToolDrifted drifted, in EventContext context, JournalTables tables)
    {
        if (drifted.ApprovedDigest == drifted.ListedDigest)
        {
            throw Reject.InvalidPayload("A tool's drift names two different metadata digests.");
        }

        if (tables.Mcp.FindTool(drifted.Server, drifted.Tool) is not { Approved: true } row || row.MetadataDigest != drifted.ApprovedDigest)
        {
            throw Reject.Precondition($"Tool '{drifted.Tool}' of MCP server '{drifted.Server}' is not approved under the digest the drift names.");
        }

        _ = tables.Mcp.TryDrift(drifted.Server, drifted.Tool, context.Seq);
    }
}
