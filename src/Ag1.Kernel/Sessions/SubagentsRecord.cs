using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// A parent's children as its stream records them (schema 6, D8; plan revision 52, T2, T10): each child's session,
/// profile, limits, run and state, and the summaries of its checkpoints, which a resumed run is given as history.
/// </summary>
internal sealed class SubagentsRecord
{
    private readonly Dictionary<SubagentId, Child> _children = [];

    /// <summary>One child.</summary>
    public sealed class Child(SubagentSpawned spawned)
    {
        public SubagentSpawned Spawned { get; } = spawned;

        public int Run { get; set; }

        public string State { get; set; } = "Spawned";

        public List<string> Checkpoints { get; } = [];

        /// <summary>The child's turns so far, across its runs: its last checkpoint's turn.</summary>
        public int Turns { get; set; }
    }

    /// <summary>The child of that id, or null when this session spawned none.</summary>
    public Child? Find(SubagentId id) => _children.GetValueOrDefault(id);

    /// <summary>The children recovery suspended, which a <c>task</c> with <c>resumeFrom</c> can continue (audit 2026-12-02, G7), oldest first.</summary>
    public IReadOnlyList<Child> Suspended =>
        [.. _children.Values.Where(static child => string.Equals(child.State, "Suspended", StringComparison.Ordinal)).OrderBy(static child => child.Spawned.OperationId.Value)];

    public void Apply(EventPayload payload)
    {
        switch (payload)
        {
            case SubagentSpawned spawned:
                _children[spawned.SubagentId] = new Child(spawned);
                break;
            case SubagentRunning running when Find(running.SubagentId) is { } child:
                (child.Run, child.State) = (running.Run, "Running");
                break;
            case SubagentCheckpointed checkpointed when Find(checkpointed.SubagentId) is { } child:
                child.State = "Checkpointed";
                child.Checkpoints.Add(checkpointed.Summary);
                child.Turns = checkpointed.Turn;
                break;
            case SubagentCompleted completed when Find(completed.SubagentId) is { } child:
                child.State = "Completed";
                break;
            case SubagentFailed failed when Find(failed.SubagentId) is { } child:
                child.State = "Failed";
                break;
            case SubagentCancelled cancelled when Find(cancelled.SubagentId) is { } child:
                child.State = "Cancelled";
                break;
            case SubagentSuspended suspended when Find(suspended.SubagentId) is { } child:
                child.State = "Suspended";
                break;
        }
    }
}
