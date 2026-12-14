using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>
/// The digests of the host-control actions (design spec P3.5 batch 3, S-P3-28): SHA-256 of a canonical JSON
/// (AG1-CJ1) object that names the subject and binds what the owner is shown. A grant binds the directory's final
/// path, volume serial and 128-bit file id, so a directory swapped after the question is refused; a revoke binds the
/// workspace and its root; a policy change binds the revision before, the whole change and the revision after, so
/// two changes asked under one revision cannot both apply.
/// </summary>
public static class ControlDigests
{
    /// <summary>The digest of granting <paramref name="plan"/>.</summary>
    public static Sha256Digest Grant(GrantPlan plan) => Compute(writer =>
    {
        writer.WriteString("fileId", plan.FileId.ToString("x32", CultureInfo.InvariantCulture));
        writer.WriteString("path", plan.RootPath);
        writer.WriteString("subject", ApprovalSubjects.WorkspaceGrant);
        writer.WriteString("volumeSerial", plan.VolumeSerial.ToString("x16", CultureInfo.InvariantCulture));
    });

    /// <summary>
    /// The digest of granting the toolchain <paramref name="plan"/> (audit 2026-12-02, C4): its final path and identity, how
    /// containers reach it, its role and every directory it puts on their search path, so that what applies is what was shown.
    /// </summary>
    public static Sha256Digest ToolchainGrant(ToolchainGrantPlan plan) => Compute(writer =>
    {
        writer.WriteString("access", plan.Access.ToString());
        writer.WriteString("fileId", plan.FileId.ToString("x32", CultureInfo.InvariantCulture));
        writer.WriteString("path", plan.Path);
        writer.WriteString("role", plan.Role.ToString());
        writer.WriteStartArray("searchDirectories");
        foreach (string directory in plan.SearchDirectories)
        {
            writer.WriteStringValue(directory);
        }

        writer.WriteEndArray();
        writer.WriteString("stream", plan.RequestedFor.ToString());
        writer.WriteString("subject", ApprovalSubjects.ToolchainGrant);
        writer.WriteString("volumeSerial", plan.VolumeSerial.ToString("x16", CultureInfo.InvariantCulture));
    });

    /// <summary>The digest of revoking the toolchain grant of <paramref name="path"/>, journaled on <paramref name="stream"/>.</summary>
    public static Sha256Digest ToolchainRevoke(string path, WorkspaceId stream) => Compute(writer =>
    {
        writer.WriteString("path", path);
        writer.WriteString("stream", stream.ToString());
        writer.WriteString("subject", ApprovalSubjects.ToolchainRevoke);
    });

    /// <summary>The digest of revoking the workspace <paramref name="workspaceId"/> rooted at <paramref name="rootPath"/>.</summary>
    public static Sha256Digest Revoke(WorkspaceId workspaceId, string rootPath) => Compute(writer =>
    {
        writer.WriteString("root", rootPath);
        writer.WriteString("subject", ApprovalSubjects.WorkspaceRevoke);
        writer.WriteString("workspaceId", workspaceId.ToString());
    });

    /// <summary>
    /// The digest of giving the session <paramref name="sessionId"/> of <paramref name="workspaceId"/> the mode
    /// <paramref name="mode"/>, looser than the policy's, asked under <paramref name="policyRevision"/> (plan revision 26).
    /// </summary>
    public static Sha256Digest ModeForSession(SessionId sessionId, WorkspaceId workspaceId, SessionMode mode, PolicyRevision policyRevision) => Compute(writer =>
    {
        writer.WriteString("mode", mode.ToString());
        writer.WriteString("policyRevision", policyRevision.ToString());
        writer.WriteString("sessionId", sessionId.ToString());
        writer.WriteString("subject", ApprovalSubjects.SessionMode);
        writer.WriteString("workspaceId", workspaceId.ToString());
    });

    /// <summary>
    /// The digest of storing (<see cref="ApprovalSubjects.SecretSet"/>) or removing (<see cref="ApprovalSubjects.SecretDelete"/>)
    /// the secret <paramref name="kind"/>/<paramref name="name"/> whose value has <paramref name="fingerprint"/> (plan revision 91, C35).
    /// </summary>
    public static Sha256Digest Secret(string subject, string kind, string name, string fingerprint) => Compute(writer =>
    {
        writer.WriteString("fingerprint", fingerprint);
        writer.WriteString("kind", kind);
        writer.WriteString("name", name);
        writer.WriteString("subject", subject);
    });

    /// <summary>
    /// The digest of an uninstall's undoing (<see cref="ApprovalSubjects.HostUninstall"/>; plan revision 124, H3): exactly the
    /// workspaces and toolchains shown, the profiles counted, and whether the vault's named entries go too.
    /// </summary>
    public static Sha256Digest Uninstall(IReadOnlyList<string> workspaces, IReadOnlyList<string> toolchains, IReadOnlyList<string> profiles, IReadOnlyList<string>? purged) => Compute(writer =>
    {
        writer.WriteStartArray("profiles");
        foreach (string profile in profiles)
        {
            writer.WriteStringValue(profile);
        }

        writer.WriteEndArray();
        writer.WriteBoolean("purge", purged is not null);
        writer.WriteStartArray("purged");
        foreach (string entry in purged ?? [])
        {
            writer.WriteStringValue(entry);
        }

        writer.WriteEndArray();
        writer.WriteString("subject", ApprovalSubjects.HostUninstall);
        writer.WriteStartArray("toolchains");
        foreach (string toolchain in toolchains)
        {
            writer.WriteStringValue(toolchain);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("workspaces");
        foreach (string workspace in workspaces)
        {
            writer.WriteStringValue(workspace);
        }

        writer.WriteEndArray();
    });

    /// <summary>
    /// The digest of an MCP host-control action of <paramref name="subject"/> (<see cref="ApprovalSubjects.McpRegister"/> or
    /// <see cref="ApprovalSubjects.McpTool"/>) on <paramref name="server"/>, bound to <paramref name="subjectDigest"/>: a registration's
    /// identity digest, or a tool's metadata digest with its trust (plan revision 110, design notes C9).
    /// </summary>
    public static Sha256Digest Mcp(string subject, string server, Sha256Digest subjectDigest) => Compute(writer =>
    {
        writer.WriteString("digest", subjectDigest.ToString());
        writer.WriteString("server", server);
        writer.WriteString("subject", subject);
    });

    /// <summary>
    /// What a tool's approval binds, for <see cref="Mcp"/> under <see cref="ApprovalSubjects.McpTool"/>: the tool, its metadata digest,
    /// and the permission and effect it is approved with (plan revision 111, design notes C10).
    /// </summary>
    public static Sha256Digest McpToolTrust(string tool, Sha256Digest metadataDigest, string permission, string effect) => Compute(writer =>
    {
        writer.WriteString("effect", effect);
        writer.WriteString("metadataDigest", metadataDigest.ToString());
        writer.WriteString("permission", permission);
        writer.WriteString("tool", tool);
    });

    /// <summary>The digest of changing the policy from <paramref name="before"/> by <paramref name="change"/> to <paramref name="after"/>.</summary>
    public static Sha256Digest PolicySet(PolicyRevision before, PolicyChange change, PolicyRevision after) => Compute(writer =>
    {
        writer.WriteStartObject("change");
        WriteEntries(writer, "addEgress", change.AddEgress);
        WriteRules(writer, "addRules", change.AddRules);

        // Only when it is part of the change, so that every other change's digest stays as it was (plan revision 92).
        if (change.HelloRequired is { } hello)
        {
            writer.WriteBoolean("hello", hello);
        }

        if (change.Mode is { } mode)
        {
            writer.WriteString("mode", mode.ToString());
        }

        WriteEntries(writer, "removeEgress", change.RemoveEgress);
        WriteRules(writer, "removeRules", change.RemoveRules);
        writer.WriteEndObject();
        writer.WriteString("revisionAfter", after.ToString());
        writer.WriteString("revisionBefore", before.ToString());
        writer.WriteString("subject", ApprovalSubjects.PolicySet);
    });

    private static void WriteEntries(Utf8JsonWriter writer, string name, IReadOnlyList<EgressAllowEntry> entries)
    {
        writer.WriteStartArray(name);
        foreach (EgressAllowEntry entry in entries)
        {
            writer.WriteStringValue(entry.Host);
        }

        writer.WriteEndArray();
    }

    private static void WriteRules(Utf8JsonWriter writer, string name, IReadOnlyList<PolicyRule> rules)
    {
        writer.WriteStartArray(name);
        foreach (PolicyRule rule in rules)
        {
            writer.WriteStartObject();
            writer.WriteStartArray("predicates");
            foreach (ArgumentPredicate predicate in rule.Predicates)
            {
                writer.WriteStartObject();
                writer.WriteString("argument", predicate.Argument);
                writer.WriteString("kind", predicate.Kind.ToString());
                writer.WriteString("value", predicate.Value);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteString("tool", rule.Tool);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static Sha256Digest Compute(Action<Utf8JsonWriter> members)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            members(writer);
            writer.WriteEndObject();
        }

        // The writer's escaping is not the canonical one, so the bytes are always passed through AG1-CJ1.
        return Sha256Digest.Compute(CanonicalJson.Canonicalize(buffer.WrittenSpan));
    }
}
