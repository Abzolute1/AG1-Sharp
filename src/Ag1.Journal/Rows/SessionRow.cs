using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Journal.Rows;

/// <summary>One row of the <c>sessions</c> projection.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="WorkspaceId">The workspace it works in.</param>
/// <param name="State">Active, suspended or closed.</param>
/// <param name="WorkspaceMutationSeq">How often the workspace changed in this session.</param>
/// <param name="PolicyRevision">The policy in force.</param>
/// <param name="EpochLastActive">The epoch that created or last resumed it.</param>
/// <param name="CreatedSeq">The sequence number of <c>session.created</c>.</param>
/// <param name="LastSeq">The sequence number of its latest event.</param>
/// <param name="Tainted">Whether content from outside the workspace was read (journal schema 3).</param>
/// <param name="ContextKey">The configuration key its requests are compiled under; null before the first (journal schema 4).</param>
/// <param name="LedgerSeq">The event its reduction ledger starts after: only later entries count (journal schema 4).</param>
/// <param name="ContextMessages">How many messages of its conversation are recorded (journal schema 4).</param>
/// <param name="Mode">Its own mode; null when it follows the policy's (journal schema 5).</param>
/// <param name="ParentSessionId">For a subagent's session, its parent (journal schema 6).</param>
/// <param name="SubagentId">For a subagent's session, the subagent it runs (journal schema 6).</param>
public sealed record SessionRow(
    SessionId SessionId,
    WorkspaceId WorkspaceId,
    SessionState State,
    long WorkspaceMutationSeq,
    PolicyRevision PolicyRevision,
    Epoch EpochLastActive,
    Seq CreatedSeq,
    Seq LastSeq,
    bool Tainted = false,
    Sha256Digest? ContextKey = null,
    Seq LedgerSeq = default,
    long ContextMessages = 0,
    SessionMode? Mode = null,
    SessionId? ParentSessionId = null,
    SubagentId? SubagentId = null);
