using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>subagents</c> projection: one child of a parent's task operation (P4.4 contract 14, schema 6).</summary>
/// <param name="SubagentId">The child.</param>
/// <param name="ParentSessionId">The parent session.</param>
/// <param name="ParentOperationId">The parent's task operation that spawned it.</param>
/// <param name="ChildSessionId">The child's own session.</param>
/// <param name="Profile">What it may do.</param>
/// <param name="State">Where it stands.</param>
/// <param name="Run">Its current run, counted from 1; 0 before its first.</param>
/// <param name="Turns">The last turn it checkpointed.</param>
/// <param name="Limits">Its limits.</param>
/// <param name="ResultArtifactId">Its result, once completed.</param>
/// <param name="Summary">Its summary, or why it failed.</param>
/// <param name="EpochLastActive">The writer epoch it last ran in.</param>
/// <param name="SpawnedSeq">The sequence number of its <c>subagent.spawned</c>.</param>
/// <param name="LastSeq">The sequence number of its last event.</param>
public sealed record SubagentRow(
    SubagentId SubagentId,
    SessionId ParentSessionId,
    OperationId ParentOperationId,
    SessionId ChildSessionId,
    SubagentProfile Profile,
    SubagentState State,
    int Run,
    int Turns,
    SubagentLimits Limits,
    ArtifactId? ResultArtifactId,
    string? Summary,
    Epoch EpochLastActive,
    Seq SpawnedSeq,
    Seq LastSeq);
