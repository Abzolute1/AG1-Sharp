using Ag1.Domain.Containment;

namespace Ag1.Domain.Policy;

/// <summary>
/// The policy decision of design spec §7.6: a pure function of structured facts. It never sees a command
/// line, a file's content or any other free text (SI-03); the only strings it compares are a tool's name and
/// the arguments that tool's catalog entry opens to user rules.
/// </summary>
/// <remarks>
/// The fixed rules F-1 … F-6 and the mode table each give an outcome, and the strictest wins: a denial beats a
/// question, a question beats permission. A user rule can only turn the mode table's question into permission;
/// it never touches what a fixed rule decided. F-7 is applied last: with nobody to ask, a question is a denial.
/// </remarks>
public static class PolicyEngine
{
    /// <summary>The tool whose every call asks: its answer is the acceptance of a plan.</summary>
    public const string SubmitPlanTool = "submit_plan";

    /// <summary>Decides whether the action described by <paramref name="facts"/> may run under <paramref name="state"/>.</summary>
    public static PolicyDecision Decide(PolicyState state, ActionFacts facts)
    {
        if (FixedDenial(state, facts) is { } denied)
        {
            return new PolicyDecision.Deny(denied);
        }

        // GitHub (2026-12-03, replacing F-9 and F-2 for it): the owner's table and the access level decide, with the one guard after
        // untrusted content (GitHubDecision). The read-only levels keep the mode table's denial of the network.
        if (facts.GitHub is { } gitHub && GitHub.GitHubDecision.Governs(state.Mode))
        {
            return GitHub.GitHubDecision.Question(state.Mode, state.Tainted, gitHub) is { } asked
                ? state.PresenterAttached ? new PolicyDecision.Ask(asked) : new PolicyDecision.Deny(DenyReason.Headless)
                : PolicyDecision.Allowed;
        }

        PolicyDecision byMode = ByMode(state, facts);
        if (byMode is PolicyDecision.Deny)
        {
            return byMode;
        }

        AskReason? question = FixedQuestion(state, facts) ?? (byMode as PolicyDecision.Ask)?.Reason;
        if (question is not { } reason)
        {
            return PolicyDecision.Allowed;
        }

        // F-7: with no presenter attached there is nobody to ask.
        return state.PresenterAttached ? new PolicyDecision.Ask(reason) : new PolicyDecision.Deny(DenyReason.Headless);
    }

    /// <summary>F-3 and F-6, the fixed rules that deny.</summary>
    private static DenyReason? FixedDenial(PolicyState state, ActionFacts facts)
    {
        bool readOnlyEffect = facts.Effect is ToolEffect.Read or ToolEffect.StateOnly;
        bool executeInReadOnlyTier = facts.Effect == ToolEffect.Execute && facts.Tier == ContainmentTier.ReadOnly;
        if (facts.Phase == GoalPhase.Planning && !readOnlyEffect && !executeInReadOnlyTier)
        {
            return DenyReason.PlanningPhase;
        }

        // F-3 for MCP (plan revision 112, C11): while a goal is planned, an MCP tool runs only when its effect is read.
        if (facts.Phase == GoalPhase.Planning && facts.Mcp is { ReadEffect: false })
        {
            return DenyReason.PlanningPhase;
        }

        return state.OnlyVerificationRemains && !facts.VerificationClass ? DenyReason.VerificationBudgetOnly : null;
    }

    /// <summary>
    /// F-1, F-2, F-4, F-8, F-9 and F-5, the fixed rules that ask, in that order, and the protected files (2026-12-03). Full access
    /// keeps only what acts as the user off the machine or was marked to ask (F-8, F-9), what is kept about the user for every
    /// session (F-4, 2026-12-12) and a plan's acceptance, which is no permission (<see cref="AccessLevels"/>). A command with the
    /// user's rights is the mode table's (<see cref="ByMode"/>).
    /// </summary>
    private static AskReason? FixedQuestion(PolicyState state, ActionFacts facts)
    {
        bool full = state.Mode == SessionMode.FullAccess;
        // Only the validated status and tail calls of an existing session job have this shape.
        bool observesJob = full && facts.Tool is "job" && facts.Effect == ToolEffect.Read && !facts.Egress;
        if (facts.Effect == ToolEffect.HostControl || (facts.Tier == ContainmentTier.HostControl && facts.Effect != ToolEffect.Execute && !observesJob))
        {
            return AskReason.HostControl;
        }

        if (!full && state.Tainted && (facts.Egress || facts.Tier == ContainmentTier.WriteNet) && !StandardWebRead(state, facts))
        {
            return AskReason.TaintedEgress;
        }

        if (!full && state.Tainted && facts.DurableState is DurableState.Workspace or DurableState.User)
        {
            return AskReason.TaintedDurableState;
        }

        // F-4, revision 38 (contract 4): what is kept for the user, across workspaces, is asked about in every mode, full access too
        // (2026-12-12). Such an entry is given to every model at every request of every session as the owner's standing preference, so
        // the owner sees its exact text first; and the journal has always refused the write without that approval, so in full access
        // a model asked to remember something about the owner was refused with nobody having been asked.
        if (facts.DurableState == DurableState.User)
        {
            return AskReason.UserDurableState;
        }

        // F-8 (plan revision 112, C11): what the owner said to ask about, and what may have any effect, is asked at every call.
        if (facts.Mcp is { AlwaysAsks: true })
        {
            return AskReason.McpTool;
        }

        // F-9 (plan revision 114, C13): a write to a service off the machine is asked at every call (P7.4 contract 8). GitHub's writes
        // carry the owner's table instead and never reach this line in the levels the table governs (2026-12-03).
        if (facts.ExternalWrite)
        {
            return AskReason.ExternalWrite;
        }

        // A plan is accepted by the user's answer to its submission (contract 16; schema 6, D1; revision 43, G4).
        // A goal started with its plan accepted by rule is not asked (2026-12-10): the owner chose so at its start.
        if (string.Equals(facts.Tool, SubmitPlanTool, StringComparison.Ordinal) && !facts.PlanByRule)
        {
            return AskReason.PlanAcceptance;
        }

        if (!full && facts.ProtectedPath)
        {
            return AskReason.ProtectedPath;
        }

        // F-5, except for Standard's web tools, which the mode table decides (2026-12-03): no toll on every search.
        bool standardWeb = state.Mode == SessionMode.Standard && AccessLevels.IsWebTool(facts.Tool);
        return !full && !standardWeb && facts.Tier == ContainmentTier.WriteNet ? AskReason.NetworkTier : null;
    }

    /// <summary>
    /// The departure from F-2 of 2026-12-03 (delegated, <see cref="AccessLevels"/>): in Standard a web search, and a fetch, whose
    /// URL or query is short, are not asked about for having read untrusted content; a long query or URL asks as F-2 always did.
    /// That is Standard's one question about the web tools (the owner, 2026-12-03: models must not be hindered in searching).
    /// </summary>
    private static bool StandardWebRead(PolicyState state, ActionFacts facts) =>
        state.Mode == SessionMode.Standard && AccessLevels.IsWebTool(facts.Tool) && !facts.WebPayloadLong;

    /// <summary>
    /// The mode table, with the user's rules applied to its questions. A rule never allows a command with the user's rights: that
    /// question is the escape from every container, answered only by the user or by full access.
    /// </summary>
    private static PolicyDecision ByMode(PolicyState state, ActionFacts facts)
    {
        PolicyDecision cell = facts.Effect switch
        {
            ToolEffect.Read or ToolEffect.StateOnly => PolicyDecision.Allowed,
            ToolEffect.Execute when facts.Tier == ContainmentTier.ReadOnly => PolicyDecision.Allowed,
            ToolEffect.Execute when facts.Tier == ContainmentTier.HostControl => state.Mode switch
            {
                SessionMode.FullAccess => PolicyDecision.Allowed,
                SessionMode.Standard when state.FullRightsAllowed => PolicyDecision.Allowed,
                SessionMode.Standard => new PolicyDecision.Ask(AskReason.FullRights),
                _ => new PolicyDecision.Deny(DenyReason.Contained),
            },
            ToolEffect.WriteWorkspace or ToolEffect.Execute => state.Mode switch
            {
                SessionMode.Standard or SessionMode.Autonomous or SessionMode.FullAccess => PolicyDecision.Allowed,
                SessionMode.Interactive => new PolicyDecision.Ask(AskReason.ModeRequiresApproval),
                _ => new PolicyDecision.Deny(DenyReason.ReadOnlyMode),
            },
            ToolEffect.Network => state.Mode switch
            {
                SessionMode.FullAccess => PolicyDecision.Allowed,
                SessionMode.Standard when AccessLevels.IsWebTool(facts.Tool) => PolicyDecision.Allowed,
                SessionMode.Standard or SessionMode.Autonomous when facts.OriginSeenThisSession => PolicyDecision.Allowed,
                SessionMode.Standard or SessionMode.Autonomous => new PolicyDecision.Ask(AskReason.NewNetworkOrigin),
                SessionMode.Interactive => new PolicyDecision.Ask(AskReason.ModeRequiresApproval),
                _ => new PolicyDecision.Deny(DenyReason.ReadOnlyMode),
            },

            // Host control has no row: F-1 decides it. An effect nobody declared is never allowed.
            ToolEffect.HostControl => PolicyDecision.Allowed,
            _ => new PolicyDecision.Deny(DenyReason.UndeclaredEffect),
        };

        return cell is PolicyDecision.Ask { Reason: not AskReason.FullRights } && state.Rules.Any(rule => rule.Matches(facts)) ? PolicyDecision.Allowed : cell;
    }
}
