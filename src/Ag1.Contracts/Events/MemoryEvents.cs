using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

// Journal schema 6 (design spec P4.4 contracts 4 to 6; plan revision 35, design notes D4 to D6):
// memory documents, episode brackets and artifact leases, on the stream of the session that changes them.

/// <summary>Which memory document a write changes.</summary>
public enum MemoryScope
{
    /// <summary>Never a scope; the value of an unset field.</summary>
    None = 0,

    /// <summary>The document of one workspace.</summary>
    Workspace,

    /// <summary>The user's own document, shared by every workspace; a write to it always asks.</summary>
    User,
}

/// <summary>How an episode ended.</summary>
public enum EpisodeOutcome
{
    /// <summary>Never an outcome; the value of an unset field.</summary>
    None = 0,

    /// <summary>Done, and verified: at least one <c>verify:</c> source whose receipt passed.</summary>
    Completed,

    /// <summary>Partly done.</summary>
    Partial,

    /// <summary>Not done.</summary>
    Failed,

    /// <summary>Given up.</summary>
    Abandoned,
}

/// <summary>Why a lease ended.</summary>
public enum LeaseRelease
{
    /// <summary>Never a reason; the value of an unset field.</summary>
    None = 0,

    /// <summary>The model released it.</summary>
    Released,

    /// <summary>Its time ran out; journaled when the next turn is admitted.</summary>
    Expired,

    /// <summary>A verification receipt that cites it was recorded.</summary>
    Receipt,
}

/// <summary>
/// <c>memory.written</c>: a new version of a memory document. The document is stored as a blob under its digest,
/// and the write is a compare-and-swap on the scope's current digest. A model's write is on its session's stream and
/// names its <c>memory</c> operation; the owner's own write (journal schema 18, owner memory of 2026-12-12) is on the
/// policy stream and names none, and only it may remove an entry from the document for good.
/// </summary>
/// <param name="Scope">The document.</param>
/// <param name="Version">Its new version, one more than the current.</param>
/// <param name="Digest">The digest of the canonical document, under which it is stored.</param>
/// <param name="ActiveEntries">How many entries of the document are active, at most 40.</param>
/// <param name="Added">The entries this write adds.</param>
/// <param name="Updated">The entries it changes.</param>
/// <param name="Archived">The entries it archives.</param>
/// <param name="WorkspaceId">For the workspace scope, the workspace.</param>
/// <param name="PreviousDigest">The digest the write replaces; absent only for version 1.</param>
/// <param name="OperationId">The <c>memory</c> operation that writes it, a write to the user's document approved; absent for the owner's own write.</param>
/// <param name="Removed">The entries the owner's own write takes out of the document for good; absent when it removes none.</param>
public sealed record MemoryWritten(
    MemoryScope Scope,
    int Version,
    Sha256Digest Digest,
    int ActiveEntries,
    IReadOnlyList<MemoryId> Added,
    IReadOnlyList<MemoryId> Updated,
    IReadOnlyList<MemoryId> Archived,
    WorkspaceId? WorkspaceId = null,
    Sha256Digest? PreviousDigest = null,
    OperationId? OperationId = null,
    IReadOnlyList<MemoryId>? Removed = null) : EventPayload
{
    /// <summary>Value equality, including the entry lists one by one.</summary>
    public bool Equals(MemoryWritten? other) =>
        other is not null
        && OperationId == other.OperationId
        && Scope == other.Scope
        && Version == other.Version
        && Digest == other.Digest
        && ActiveEntries == other.ActiveEntries
        && Same.Items(Added, other.Added)
        && Same.Items(Updated, other.Updated)
        && Same.Items(Archived, other.Archived)
        && Same.Items(Removed, other.Removed)
        && WorkspaceId == other.WorkspaceId
        && PreviousDigest == other.PreviousDigest;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Scope, Version, Digest);
}

/// <summary>One claim an episode ends with, under the kind and provenance rules of task state.</summary>
/// <param name="Kind">Its kind.</param>
/// <param name="Statement">What it says, at most 600 UTF-16 units.</param>
/// <param name="Sources">Its references, at most 10.</param>
/// <param name="Confidence">How sure the model is, when it says.</param>
public sealed record EpisodeClaim(TaskEntryKind Kind, string Statement, IReadOnlyList<string> Sources, Confidence? Confidence = null)
{
    /// <summary>Value equality, including the sources one by one.</summary>
    public bool Equals(EpisodeClaim? other) =>
        other is not null
        && Kind == other.Kind
        && string.Equals(Statement, other.Statement, StringComparison.Ordinal)
        && Same.Items(Sources, other.Sources)
        && Confidence == other.Confidence;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Kind, Sources.Count);
}

/// <summary><c>episode.opened</c>: an episode bracket opens; a session has one open at most.</summary>
/// <param name="EpisodeId">The episode.</param>
/// <param name="Title">Its title.</param>
public sealed record EpisodeOpened(EpisodeId EpisodeId, string Title) : EventPayload;

/// <summary><c>episode.closed</c>: the open episode closes with its outcome and claims.</summary>
/// <param name="EpisodeId">The episode.</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="Claims">What it established, at most 20.</param>
/// <param name="FirstSeq">The first journal sequence number the episode covers.</param>
/// <param name="LastSeq">The last.</param>
public sealed record EpisodeClosed(EpisodeId EpisodeId, EpisodeOutcome Outcome, IReadOnlyList<EpisodeClaim> Claims, long FirstSeq, long LastSeq) : EventPayload
{
    /// <summary>Value equality, including the claims one by one.</summary>
    public bool Equals(EpisodeClosed? other) =>
        other is not null
        && EpisodeId == other.EpisodeId
        && Outcome == other.Outcome
        && Same.Items(Claims, other.Claims)
        && FirstSeq == other.FirstSeq
        && LastSeq == other.LastSeq;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(EpisodeId, Outcome, Claims.Count);
}

/// <summary>
/// <c>lease.granted</c>: an artifact is pinned in the session's context, or its lease is renewed. The journal
/// computes the expiry from the stamped time.
/// </summary>
/// <param name="ArtifactId">The artifact.</param>
/// <param name="Minutes">For how long, 1 to 1,440.</param>
public sealed record LeaseGranted(ArtifactId ArtifactId, int Minutes) : EventPayload;

/// <summary><c>lease.released</c>: a lease ends.</summary>
/// <param name="ArtifactId">The artifact.</param>
/// <param name="Reason">Why.</param>
public sealed record LeaseReleased(ArtifactId ArtifactId, LeaseRelease Reason) : EventPayload;
