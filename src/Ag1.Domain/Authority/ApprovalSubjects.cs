using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>
/// What an approval asks about (design spec P3.5 batch 3, S-P3-28): an operation of a session, or one of the
/// host-control actions, each journaled on the stream it changes. Journal schema 6 adds the five owner decisions of a
/// session (P4.4, design notes D9), asked on the stream of the session they change.
/// </summary>
public static class ApprovalSubjects
{
    /// <summary>An operation a session proposed.</summary>
    public const string Operation = "operation";

    /// <summary>Granting a directory as a workspace.</summary>
    public const string WorkspaceGrant = "workspace.grant";

    /// <summary>Revoking a workspace.</summary>
    public const string WorkspaceRevoke = "workspace.revoke";

    /// <summary>Changing the policy.</summary>
    public const string PolicySet = "policy.set";

    /// <summary>A mode looser than the policy's for one session (plan revision 26), asked on its workspace's stream.</summary>
    public const string SessionMode = "session.mode";

    /// <summary>Accepting or returning a goal that requires review.</summary>
    public const string GoalReview = "goal.review";

    /// <summary>Resuming a stalled goal.</summary>
    public const string GoalResume = "goal.resume";

    /// <summary>Reviewing a goal's unresolved reservations; they stay charged in full.</summary>
    public const string BudgetResolve = "budget.resolve";

    /// <summary>Pinning a verifier whose definition the workspace changed.</summary>
    public const string VerifierActivate = "verifier.activate";

    /// <summary>Restoring the before-image of a write or an edit.</summary>
    public const string Undo = "undo";

    /// <summary>Storing a secret in the vault (SI-11, "secret entry"; plan revision 91, C35).</summary>
    public const string SecretSet = "secret.set";

    /// <summary>Removing a secret from the vault (plan revision 91, C35).</summary>
    public const string SecretDelete = "secret.delete";

    /// <summary>Registering an MCP server, all its definition shown (P7.4 contract 3; plan revision 109, design notes C8).</summary>
    public const string McpRegister = "mcp.register";

    /// <summary>Approving one tool of an MCP server, with its permission and effect (P7.4 contract 4; plan revision 109, C8).</summary>
    public const string McpTool = "mcp.tool";

    /// <summary>Undoing what the Host made on this machine before an uninstall (P8.4 contract 5; plan revision 124, H3).</summary>
    public const string HostUninstall = "host.uninstall";

    /// <summary>
    /// Granting a toolchain directory or a package cache to every container (audit 2026-12-02, C4), as the owner is shown it.
    /// Journal schema 10 has no such subject: the question is journaled as <see cref="JournalSubjectOf"/> says, on a stream
    /// of its own, and its digest binds this subject.
    /// </summary>
    public const string ToolchainGrant = "toolchain.grant";

    /// <summary>Revoking a toolchain grant, as the owner is shown it; journaled as <see cref="JournalSubjectOf"/> says.</summary>
    public const string ToolchainRevoke = "toolchain.revoke";

    /// <summary>
    /// The subject a host-control question of <paramref name="subject"/> is journaled under. Schema 10's approvals table
    /// admits only its own subjects, so a toolchain's question is journaled as <see cref="WorkspaceGrant"/> on the stream of
    /// a workspace id drawn for it and never granted, and is spent in the batch that records the toolchain's grant or
    /// revoke. Every other subject is journaled as itself.
    /// </summary>
    public static string JournalSubjectOf(string subject) => subject is ToolchainGrant or ToolchainRevoke ? WorkspaceGrant : subject;

    /// <summary>The kind of stream a host-control approval of <paramref name="subject"/> is journaled on; null for any other subject.</summary>
    public static StreamKind? StreamOf(string subject) => subject switch
    {
        WorkspaceGrant or WorkspaceRevoke or SessionMode => StreamKind.Workspace,
        PolicySet or SecretSet or SecretDelete or McpRegister or McpTool or HostUninstall => StreamKind.Policy,
        GoalReview or GoalResume or BudgetResolve or VerifierActivate or Undo => StreamKind.Session,
        _ => null,
    };

    /// <summary>Whether <paramref name="subject"/> names an approval of this schema.</summary>
    public static bool IsKnown(string subject) => subject is Operation || StreamOf(subject) is not null;

    /// <summary>Whether <paramref name="subject"/> is an owner decision of a session: one approval pays for exactly one decision.</summary>
    public static bool IsDecision(string subject) => StreamOf(subject) == StreamKind.Session;
}
