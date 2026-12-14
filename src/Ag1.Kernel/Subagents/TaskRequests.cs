using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Subagents;

/// <summary>
/// A <c>task</c> call before it runs (plan revision 52, T1, T10): the policy is told the profile's reach (explore is
/// Read in T1, implement WriteWorkspace in T2), and a resumption names a suspended child of this session.
/// </summary>
internal static class TaskRequests
{
    public static OperationRequest Request(ExecutionScope scope, ToolCallBlock call, PreparedToolCall prepared)
    {
        TaskCall task = TaskCall.Read(call.Arguments);
        bool implement = task.Profile == SubagentProfile.Implement;
        ToolEffect effect = implement ? ToolEffect.WriteWorkspace : ToolEffect.Read;
        ContainmentTier tier = implement ? scope.TierFor(effect, ContainmentTier.Write) : ContainmentTier.ReadOnly;
        var request = new OperationRequest(
            prepared.Entry.Name,
            prepared.Entry,
            call.Id,
            prepared.ArgsCanonical,
            effect,
            tier,
            MutatesWorkspace: implement,
            prepared.TimeoutMs,
            prepared.RuleArguments,
            Target: null,
            () => scope.Ports.Catalog.Describe(prepared, scope.Environment, preview: null));
        return Refusal(scope, task) is { } refused ? request with { Refusal = refused } : request;
    }

    /// <summary>
    /// A resumption of no suspended child, or with another profile than the child's: the policy judged the call by the profile it
    /// names, and a resumed child runs with its own, so the two must be one (audit 2026-12-02, G7).
    /// </summary>
    private static ToolException? Refusal(ExecutionScope scope, TaskCall task) => task.ResumeFrom switch
    {
        null => null,
        { } resume when scope.Record.Subagents.Find(resume) is not { State: "Suspended" } =>
            new ToolException(ErrorCodes.ToolArgumentsInvalid, $"resumeFrom names {TypedId.Format(resume)}, which is no interrupted subagent of this session."),
        { } resume when scope.Record.Subagents.Find(resume) is { Spawned.Profile: var profile } && profile != task.Profile =>
            new ToolException(ErrorCodes.ToolArgumentsInvalid, $"{TypedId.Format(resume)} is an {(profile == SubagentProfile.Implement ? "implement" : "explore")} subagent: resume it with that profile."),
        _ => null,
    };
}
