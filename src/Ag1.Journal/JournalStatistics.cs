using Ag1.Domain.Primitives;

namespace Ag1.Journal;

/// <summary>Row counts of a journal, for inspection.</summary>
/// <param name="HeadSeq">The sequence number of the last event.</param>
/// <param name="Epoch">The current writer epoch.</param>
/// <param name="Events">The number of events.</param>
/// <param name="Epochs">The number of writer epochs.</param>
/// <param name="Sessions">The number of sessions.</param>
/// <param name="Operations">The number of operations.</param>
/// <param name="Approvals">The number of approvals.</param>
/// <param name="Tickets">The number of tickets.</param>
/// <param name="Blobs">The number of indexed blobs.</param>
/// <param name="BlobBytes">The total size of the indexed blobs.</param>
/// <param name="WorkspaceGrants">The number of workspace grants, active and revoked.</param>
/// <param name="ToolchainGrants">The number of toolchain grants, active and revoked.</param>
/// <param name="OperationsByState">How many operations are in each state, by state name.</param>
public sealed record JournalStatistics(
    Seq HeadSeq,
    Epoch Epoch,
    long Events,
    long Epochs,
    long Sessions,
    long Operations,
    long Approvals,
    long Tickets,
    long Blobs,
    long BlobBytes,
    long WorkspaceGrants,
    long ToolchainGrants,
    IReadOnlyDictionary<string, long> OperationsByState)
{
    /// <summary>Rows of <c>turns</c> (journal schema 3).</summary>
    public long Turns { get; init; }

    /// <summary>Rows of <c>policy_rules</c> (journal schema 3).</summary>
    public long PolicyRules { get; init; }

    /// <summary>Rows of <c>artifacts</c> (journal schema 4).</summary>
    public long Artifacts { get; init; }

    /// <summary>Rows of <c>context_ledger</c> (journal schema 4).</summary>
    public long LedgerEntries { get; init; }

    /// <summary>Rows of <c>egress_requests</c> (journal schema 4).</summary>
    public long EgressRequests { get; init; }

    /// <summary>Rows of <c>policy_egress</c> (journal schema 4).</summary>
    public long PolicyEgressEntries { get; init; }
}
