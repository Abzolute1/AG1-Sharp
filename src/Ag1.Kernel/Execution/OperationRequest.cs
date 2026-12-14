using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>One operation to run through the journal-first executor.</summary>
/// <param name="Kind">What the journal calls it: the tool's name, or the name with a suffix for a dry run.</param>
/// <param name="Entry">The tool.</param>
/// <param name="CallId">What distinguishes this call within its turn: the model's tool call id, or one the kernel makes for a call of its own.</param>
/// <param name="ArgsCanonical">The arguments, exactly as the tool host will run them.</param>
/// <param name="Effect">What the operation can do; a dry run only reads.</param>
/// <param name="Tier">The tier it runs in.</param>
/// <param name="MutatesWorkspace">Whether it can change the workspace.</param>
/// <param name="TimeoutMs">How long it may run.</param>
/// <param name="RuleArguments">The argument values user rules may test.</param>
/// <param name="Target">For a file change: the digests before and intended, which are recorded before the change is made.</param>
/// <param name="Describe">Produces the action's complete description for an approver; called only when the user is asked.</param>
/// <param name="ProbeArguments">For a file change: the arguments of its dry run, with which the state of the file can be read again if the change is interrupted.</param>
/// <param name="Origins">
/// For a tool with an egress path: the origins the call may reach through the Host, which the approver is shown
/// (design spec §7.6). Null for every other tool.
/// </param>
/// <param name="CommandDigest">
/// For a tool that starts a process: the digest of exactly what it starts (plan revision 30), which the action
/// digest binds and the tool host checks. Null for every other tool.
/// </param>
internal sealed record OperationRequest(
    string Kind,
    ToolCatalogEntry Entry,
    string CallId,
    ReadOnlyMemory<byte> ArgsCanonical,
    ToolEffect Effect,
    ContainmentTier Tier,
    bool MutatesWorkspace,
    int TimeoutMs,
    IReadOnlyDictionary<string, string> RuleArguments,
    TargetChange? Target,
    Func<IReadOnlyList<ApprovalField>> Describe,
    ReadOnlyMemory<byte>? ProbeArguments = null,
    IReadOnlyList<string>? Origins = null,
    Sha256Digest? CommandDigest = null)
{
    /// <summary>
    /// The digest of the file before the change, recorded when the operation starts. The journal records the two
    /// digests together or not at all, so a file that does not exist yet is recorded as the all-zero digest.
    /// </summary>
    public Sha256Digest? TargetBefore => TargetIntended is null ? null : Target!.Before ?? Sha256Digest.Zero;

    /// <summary>
    /// For a <c>task_state</c> call that names <c>file:</c> references: each path's SHA-256 as the contained dry run
    /// found it, null for a path with no file; null when the dry run did not succeed (plan revision 36, K4).
    /// </summary>
    public IReadOnlyDictionary<string, string?>? VerifiedFiles { get; init; }

    /// <summary>
    /// The state this call changes that may outlive the session, when it is not the tool's own: a memory call's is its
    /// scope's (plan revision 38, S3). Null for every other call. Fixed rule F-4 reads it.
    /// </summary>
    public DurableState? DurableState { get; init; }

    /// <summary>
    /// What the tool host is sent, when it is not the model's arguments: a check's resolved invocation (plan revision
    /// 40, C3), fully bound by <see cref="CommandDigest"/>. The operation keeps the model's arguments, by which its
    /// call is found again. Null for every other call.
    /// </summary>
    public ReadOnlyMemory<byte>? HostArguments { get; init; }

    /// <summary>
    /// The tool host's tool that runs the operation, when it is not its entry's: a <c>github</c> fetch, pull or clone, which the tool host's
    /// <c>gitwire</c> takes in (GitHub stage 2). The operation keeps its entry, by which its call is found again. Null for every other call.
    /// </summary>
    public string? ToolHostTool { get; init; }

    /// <summary>
    /// Events the outcome brings with it, made from the tool host's receipt and the streams it sent, appended in the
    /// batch that settles the operation, right after its outcome: a check's output artifact and receipt (plan revision
    /// 41, R5). Not called for a cancelled operation.
    /// </summary>
    public Func<OperationRecord, ToolReceipt, IReadOnlyDictionary<string, BlobReference>, Task<IReadOnlyList<EventPayload>>>? Settles { get; init; }

    /// <summary>
    /// Run once the operation has started and before anything is sent: a check takes the revision before its run
    /// (plan revision 41, R8). When it throws an <see cref="Ag1Exception"/> the operation fails with that code and
    /// nothing is sent.
    /// </summary>
    public Func<CancellationToken, Task>? BeforeSend { get; init; }

    /// <summary>
    /// Why the call cannot run, found before it was proposed: the operation is started and failed with it, and nothing
    /// is sent (plan revision 41, R7, a <c>check.refused</c>). Null for every call that runs.
    /// </summary>
    public Ag1Exception? Refusal { get; init; }

    /// <summary>
    /// Whether the call writes to a service off the machine: <c>github</c>'s comment and pull request (P7.4 contract 8; plan revision
    /// 114, C13). Fixed rule F-9 asks about it at every call.
    /// </summary>
    public bool ExternalWrite { get; init; }

    /// <summary>
    /// For <c>github</c>: what the owner's GitHub table said of the call (2026-12-03), which the policy decides from in place of F-9 under
    /// the access levels the table governs. Null for every other call.
    /// </summary>
    public Ag1.Domain.GitHub.GitHubFacts? GitHub { get; init; }

    /// <summary>
    /// Appended once the operation is proposed and before it is decided: a plan's submission, which the journal takes
    /// only while its operation waits for an answer (plan revision 43, G4). Null for every other call.
    /// </summary>
    public Func<OperationRecord, Task>? AfterProposed { get; init; }

    /// <summary>
    /// For a <c>todo</c> call that marks steps of an accepted plan done: what they are judged by, read before it was proposed
    /// (2026-12-10). Null for every other call.
    /// </summary>
    public Goals.StepFacts? Steps { get; init; }

    /// <summary>For a <c>submit_plan</c> of a goal whose plan is accepted by the owner's rule (2026-12-10): not put to them.</summary>
    public bool PlanByRule { get; init; }

    /// <summary>For a <c>submit_plan</c>: the goal and the plan it submits (G4). Null for every other call.</summary>
    public (GoalId Goal, PlanId Plan)? Plan { get; init; }

    /// <summary>
    /// For a Kernel tool's call whose events were worked out before it was proposed: a change to a plan's draft (2026-12-10), run once
    /// the operation has started. Null for every other call, which its tool's own run settles.
    /// </summary>
    public Func<KernelPlan>? Planned { get; init; }

    /// <summary>For <c>mcp_call</c>, the owner's grant of the tool, which decides its policy flags and is what its run calls (plan revision 112, C11).</summary>
    public Ag1.Domain.Mcp.McpGrant? McpGrant { get; init; }

    /// <summary>
    /// Whether this call can carry data off the machine when its tool's entry does not say so for every call: an MCP server's search
    /// or call over HTTP (plan revision 113, C12), which F-2 then asks about in a tainted session. Null keeps the entry's.
    /// </summary>
    public bool? Egress { get; init; }

    /// <summary>For a <c>task</c> the Kernel runs in an Ultra turn: the child's part, item and tools (parallel subagents of 2026-12-03). Null otherwise.</summary>
    public Subagents.ChildOrder? Child { get; init; }

    /// <summary>
    /// Whether this <c>check</c> is a review (2026-12-10): the Kernel runs it, a reviewer in a session of its own between the operation's
    /// start and its outcome, and no tool host is asked.
    /// </summary>
    public bool Review { get; init; }

    /// <summary>For a <c>read</c> of a skill (skills of 2026-12-10): what it asks for; the Kernel runs it, never the tool host.</summary>
    public Skills.SkillOrder? Skill { get; init; }

    /// <summary>The digest the change intends; null when the operation changes no file.</summary>
    public Sha256Digest? TargetIntended => Target?.After;
}
