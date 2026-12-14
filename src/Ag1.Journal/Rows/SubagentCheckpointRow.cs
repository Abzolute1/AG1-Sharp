using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>subagent_checkpoints</c> projection: one checkpoint of a child (P4.4 contract 14, schema 6).</summary>
/// <param name="SubagentId">The child.</param>
/// <param name="CheckpointNo">Its number among the child's checkpoints, counted from 1.</param>
/// <param name="Run">The run it belongs to.</param>
/// <param name="Turn">The child's turn.</param>
/// <param name="Summary">What the child had found.</param>
/// <param name="EvidenceRefs">Its references, as their canonical JSON array.</param>
/// <param name="Seq">The sequence number of its event.</param>
public sealed record SubagentCheckpointRow(SubagentId SubagentId, int CheckpointNo, int Run, int Turn, string Summary, string EvidenceRefs, Seq Seq);
