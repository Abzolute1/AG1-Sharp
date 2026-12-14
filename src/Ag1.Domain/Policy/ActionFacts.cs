using Ag1.Domain.Containment;

namespace Ag1.Domain.Policy;

/// <summary>
/// The structured facts of one action, which are all a policy decision may read (design spec §7.6, SI-03).
/// There is no member for a command line or for content: only the arguments a tool's catalog entry opens to
/// user rules are here, and no tool opens free text.
/// </summary>
/// <param name="Tool">The tool's name.</param>
/// <param name="Effect">The tool's declared effect.</param>
/// <param name="Tier">The tier the action would run in.</param>
/// <param name="Egress">Whether the tool's arguments can carry data off the machine.</param>
/// <param name="DurableState">The widest persistent state the tool can change.</param>
/// <param name="Phase">The phase of the goal the action belongs to.</param>
/// <param name="VerificationClass">Whether the tool counts as verification for the budget.</param>
/// <param name="OriginSeenThisSession">For a network tool: whether its origin was already used in this session.</param>
/// <param name="RuleArguments">The tool's rule-matchable top-level scalar arguments, by name.</param>
/// <param name="Mcp">For <c>mcp_call</c>, what the owner's grant of the tool says (plan revision 112, design notes C11); otherwise null.</param>
/// <param name="ExternalWrite">Whether the action writes to a service off the machine, as <c>github</c>'s comment and pull request do (F-9; plan revision 114, design notes C13).</param>
/// <param name="ProtectedPath">
/// Whether a write or edit names a protected file (2026-12-03, <see cref="AccessLevels"/>): the Kernel matches the path, the
/// policy reads only this flag.
/// </param>
/// <param name="WebPayloadLong">
/// For a web tool (2026-12-03): a fetch whose URL's query and fragment, or a search whose query, is longer than
/// <see cref="AccessLevels.MaxQuietFetchQuery"/> or <see cref="AccessLevels.MaxQuietSearchQuery"/>; the Kernel measures, the
/// policy reads only this flag.
/// </param>
/// <param name="GitHub">
/// For <c>github</c> (2026-12-03): what the owner's GitHub table said of the action (<see cref="GitHub.GitHubDecision"/>); the access level
/// and the taint are applied by the policy. Null for every other tool.
/// </param>
/// <param name="PlanByRule">
/// For <c>submit_plan</c> (2026-12-10): the owner started the goal choosing that its plan is accepted once the harness's checks pass, so
/// the plan is not put to them. Set only by the Kernel, from the goal's start; false for every other action.
/// </param>
public sealed record ActionFacts(
    string Tool,
    ToolEffect Effect,
    ContainmentTier Tier,
    bool Egress,
    DurableState DurableState,
    GoalPhase Phase,
    bool VerificationClass,
    bool OriginSeenThisSession,
    IReadOnlyDictionary<string, string> RuleArguments,
    McpFacts? Mcp = null,
    bool ExternalWrite = false,
    bool ProtectedPath = false,
    bool WebPayloadLong = false,
    GitHub.GitHubFacts? GitHub = null,
    bool PlanByRule = false);
