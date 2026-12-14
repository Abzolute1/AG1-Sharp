using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// Design spec §7.6, AC-3.04: the fixed rules F-1 … F-7. No mode, rule or flag overrides them; where several
/// apply, the strictest outcome wins.
/// </summary>
public sealed class FixedRuleTests
{
    private static readonly SessionMode[] Modes = [SessionMode.Interactive, SessionMode.Autonomous, SessionMode.ReadOnly];

    [Theory]
    [InlineData(SessionMode.Interactive)]
    [InlineData(SessionMode.Autonomous)]
    [InlineData(SessionMode.ReadOnly)]
    public void F1_host_control_is_always_asked_and_denied_when_nobody_can_answer(SessionMode mode)
    {
        ActionFacts byEffect = Facts.Of(ToolEffect.HostControl, ContainmentTier.Write);
        ActionFacts byTier = Facts.Of(ToolEffect.Read, ContainmentTier.HostControl);

        Assert.Equal("Ask:HostControl", Facts.Text(PolicyEngine.Decide(Facts.State(mode), byEffect)));
        Assert.Equal("Ask:HostControl", Facts.Text(PolicyEngine.Decide(Facts.State(mode), byTier)));
        Assert.Equal("Deny:Headless", Facts.Text(PolicyEngine.Decide(Facts.State(mode) with { PresenterAttached = false }, byEffect)));
        Assert.Equal("Deny:Headless", Facts.Text(PolicyEngine.Decide(Facts.State(mode) with { PresenterAttached = false }, byTier)));
    }

    /// <summary>
    /// Changed on 2026-12-03 (the access levels): a command in the host-control tier is the run with the user's full rights. It was
    /// asked in every mode; now only Standard asks (FullRights), Full access runs it, and every other mode, Locked down among them,
    /// denies it: they keep every command contained, which is stricter than asking.
    /// </summary>
    [Fact]
    public void F1_executing_in_the_host_control_tier_is_the_levels_to_decide_and_never_runs_unasked_below_full_access()
    {
        ActionFacts action = Facts.Of(ToolEffect.Execute, ContainmentTier.HostControl);

        Assert.Equal("Deny:Contained", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Autonomous), action)));
        Assert.Equal("Deny:Contained", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Interactive), action)));
        Assert.Equal("Deny:Contained", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.ReadOnly), action)));
        Assert.Equal("Ask:FullRights", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Standard), action)));
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.FullAccess), action)));

        // Any other effect in that tier is host control proper, asked in every level.
        Assert.Equal("Ask:HostControl", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.FullAccess), Facts.Of(ToolEffect.HostControl, ContainmentTier.HostControl))));
    }

    [Fact]
    public void F2_a_tainted_session_is_asked_before_anything_that_can_carry_data_out()
    {
        PolicyState tainted = Facts.State(SessionMode.Autonomous) with { Tainted = true };
        ActionFacts egress = Facts.Of(ToolEffect.Read, ContainmentTier.ReadOnly) with { Egress = true };
        ActionFacts networkTier = Facts.Of(ToolEffect.Execute, ContainmentTier.WriteNet);

        Assert.Equal("Ask:TaintedEgress", Facts.Text(PolicyEngine.Decide(tainted, egress)));
        Assert.Equal("Ask:TaintedEgress", Facts.Text(PolicyEngine.Decide(tainted, networkTier)));
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(tainted with { Tainted = false }, egress)));
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(tainted, egress with { Egress = false })));
        Assert.Equal("Deny:Headless", Facts.Text(PolicyEngine.Decide(tainted with { PresenterAttached = false }, egress)));
    }

    [Theory]
    [InlineData(ToolEffect.Read, ContainmentTier.ReadOnly, "Allow")]
    [InlineData(ToolEffect.StateOnly, ContainmentTier.None, "Allow")]
    [InlineData(ToolEffect.Execute, ContainmentTier.ReadOnly, "Allow")]
    [InlineData(ToolEffect.Execute, ContainmentTier.Write, "Deny:PlanningPhase")]
    [InlineData(ToolEffect.WriteWorkspace, ContainmentTier.Write, "Deny:PlanningPhase")]
    [InlineData(ToolEffect.Network, ContainmentTier.None, "Deny:PlanningPhase")]
    [InlineData(ToolEffect.HostControl, ContainmentTier.HostControl, "Deny:PlanningPhase")]
    public void F3_while_a_goal_is_planned_only_reading_is_permitted(ToolEffect effect, ContainmentTier tier, string expected)
    {
        ActionFacts planning = Facts.Of(effect, tier) with { Phase = GoalPhase.Planning };

        foreach (SessionMode mode in Modes)
        {
            Assert.Equal(expected, Facts.Text(PolicyEngine.Decide(Facts.State(mode), planning)));
        }

        // The same action in the executing phase is not denied by this rule.
        Assert.NotEqual("Deny:PlanningPhase", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Autonomous), planning with { Phase = GoalPhase.Executing })), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(DurableState.None, "Allow")]
    [InlineData(DurableState.Session, "Allow")]
    [InlineData(DurableState.Workspace, "Ask:TaintedDurableState")]
    [InlineData(DurableState.User, "Ask:TaintedDurableState")]
    public void F4_a_tainted_session_is_asked_before_changing_state_that_outlives_it(DurableState durable, string expected)
    {
        PolicyState tainted = Facts.State(SessionMode.Autonomous) with { Tainted = true };
        ActionFacts action = Facts.Of(ToolEffect.StateOnly, ContainmentTier.None) with { DurableState = durable };

        Assert.Equal(expected, Facts.Text(PolicyEngine.Decide(tainted, action)));

        // Untainted, only what is kept for the user is asked about (revision 38, contract 4).
        Assert.Equal(durable == DurableState.User ? "Ask:UserDurableState" : "Allow", Facts.Text(PolicyEngine.Decide(tainted with { Tainted = false }, action)));
    }

    [Fact]
    public void F4_what_is_kept_for_the_user_is_asked_about_in_every_mode_and_denied_with_nobody_to_ask()
    {
        ActionFacts user = Facts.Of(ToolEffect.StateOnly, ContainmentTier.ReadOnly) with { DurableState = DurableState.User };
        ActionFacts workspace = user with { DurableState = DurableState.Workspace };

        // Full access too (2026-12-12): the entry is given to every model from then on, and the journal refuses the write unapproved.
        foreach (SessionMode mode in (SessionMode[])[.. Modes, SessionMode.FullAccess])
        {
            Assert.Equal("Ask:UserDurableState", Facts.Text(PolicyEngine.Decide(Facts.State(mode), user)));
            Assert.Equal("Ask:UserDurableState", Facts.Text(PolicyEngine.Decide(Facts.State(mode) with { Tainted = mode == SessionMode.FullAccess }, user)));
            Assert.Equal("Deny:Headless", Facts.Text(PolicyEngine.Decide(Facts.State(mode) with { PresenterAttached = false }, user)));
            Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(Facts.State(mode), workspace)));
        }
    }

    [Fact]
    public void A_submitted_plan_is_asked_about_in_every_mode_whatever_the_rules_and_denied_with_nobody_to_ask()
    {
        // Contract 16, schema 6 D1, plan revision 43 G4: the user's answer to submit_plan is the plan's acceptance.
        ActionFacts plan = Facts.Of(ToolEffect.StateOnly, ContainmentTier.ReadOnly) with { Tool = "submit_plan" };
        ActionFacts todo = plan with { Tool = "todo" };

        foreach (SessionMode mode in Modes)
        {
            Assert.Equal("Ask:PlanAcceptance", Facts.Text(PolicyEngine.Decide(Facts.State(mode), plan)));
            Assert.Equal("Ask:PlanAcceptance", Facts.Text(PolicyEngine.Decide(Facts.State(mode) with { Rules = [new PolicyRule("submit_plan", [])] }, plan)));
            Assert.Equal("Deny:Headless", Facts.Text(PolicyEngine.Decide(Facts.State(mode) with { PresenterAttached = false }, plan)));
            Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(Facts.State(mode), todo)));
        }
    }

    [Fact]
    public void F5_the_network_tier_is_always_asked()
    {
        ActionFacts action = Facts.Of(ToolEffect.Execute, ContainmentTier.WriteNet);

        Assert.Equal("Ask:NetworkTier", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Autonomous), action)));
        Assert.Equal("Ask:NetworkTier", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Interactive), action)));
        Assert.Equal("Deny:ReadOnlyMode", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.ReadOnly), action)));
        Assert.Equal("Deny:Headless", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Autonomous) with { PresenterAttached = false }, action)));
    }

    [Fact]
    public void F6_when_only_verification_remains_in_the_budget_nothing_else_runs()
    {
        PolicyState reserved = Facts.State(SessionMode.Autonomous) with { OnlyVerificationRemains = true };
        ActionFacts ordinary = Facts.Of(ToolEffect.Read, ContainmentTier.ReadOnly);

        Assert.Equal("Deny:VerificationBudgetOnly", Facts.Text(PolicyEngine.Decide(reserved, ordinary)));
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(reserved, ordinary with { VerificationClass = true })));
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(reserved with { OnlyVerificationRemains = false }, ordinary)));
    }

    [Fact]
    public void F7_with_nobody_to_ask_a_question_is_a_denial_and_nothing_else_changes()
    {
        PolicyState headless = Facts.State(SessionMode.Interactive) with { PresenterAttached = false };

        Assert.Equal("Deny:Headless", Facts.Text(PolicyEngine.Decide(headless, Facts.Of(ToolEffect.WriteWorkspace, ContainmentTier.Write))));
        Assert.Equal("Deny:Headless", Facts.Text(PolicyEngine.Decide(headless, Facts.Of(ToolEffect.Execute, ContainmentTier.Write))));
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(headless, Facts.Of(ToolEffect.Read, ContainmentTier.ReadOnly))));
        Assert.Equal("Deny:ReadOnlyMode", Facts.Text(PolicyEngine.Decide(headless with { Mode = SessionMode.ReadOnly }, Facts.Of(ToolEffect.WriteWorkspace, ContainmentTier.Write))));
    }

    [Fact]
    public void A_denial_beats_a_question_and_the_first_denying_rule_gives_the_reason()
    {
        PolicyState tainted = Facts.State(SessionMode.ReadOnly) with { Tainted = true, OnlyVerificationRemains = true };
        ActionFacts action = Facts.Of(ToolEffect.WriteWorkspace, ContainmentTier.WriteNet) with { Egress = true, Phase = GoalPhase.Planning };

        Assert.Equal("Deny:PlanningPhase", Facts.Text(PolicyEngine.Decide(tainted, action)));
        Assert.Equal("Deny:VerificationBudgetOnly", Facts.Text(PolicyEngine.Decide(tainted, action with { Phase = GoalPhase.Executing })));
        Assert.Equal("Deny:ReadOnlyMode", Facts.Text(PolicyEngine.Decide(tainted with { OnlyVerificationRemains = false }, action with { Phase = GoalPhase.Executing })));
        Assert.Equal("Ask:TaintedEgress", Facts.Text(PolicyEngine.Decide(tainted with { OnlyVerificationRemains = false, Mode = SessionMode.Autonomous }, action with { Phase = GoalPhase.Executing })));
    }

    [Fact]
    public void Over_every_combination_of_facts_the_fixed_rules_hold()
    {
        int decided = 0;
        foreach ((PolicyState state, ActionFacts action) in EveryCombination())
        {
            string decision = Facts.Text(PolicyEngine.Decide(state, action));
            decided++;
            bool allowed = string.Equals(decision, "Allow", StringComparison.Ordinal);
            string where = $"{state.Mode} tainted={state.Tainted} presenter={state.PresenterAttached} reserved={state.OnlyVerificationRemains} / {action.Effect} {action.Tier} egress={action.Egress} {action.DurableState} {action.Phase} → {decision}";

            Assert.False(!state.PresenterAttached && decision.StartsWith("Ask", StringComparison.Ordinal), "asked with nobody to answer: " + where);

            // Full access lets these through by the owner's choice (2026-12-03); every other level, Locked down among them, never does.
            bool full = state.Mode == SessionMode.FullAccess;
            Assert.False(allowed && action.Effect == ToolEffect.HostControl, "host control allowed: " + where);
            Assert.False(allowed && !full && action.Tier == ContainmentTier.HostControl, "host control tier allowed below full access: " + where);
            Assert.False(allowed && !full && action.Tier == ContainmentTier.WriteNet, "network tier allowed: " + where);
            Assert.False(allowed && !full && state.Tainted && action.Egress, "tainted egress allowed: " + where);
            Assert.False(allowed && !full && state.Tainted && action.DurableState is DurableState.Workspace or DurableState.User, "tainted durable write allowed: " + where);
            Assert.False(allowed && state.OnlyVerificationRemains, "reserved budget spent: " + where);
            Assert.False(allowed && state.Mode is SessionMode.ReadOnly or SessionMode.None && action.Effect is ToolEffect.WriteWorkspace or ToolEffect.Network, "read-only mode wrote or went out: " + where);
            Assert.False(allowed && action.Effect is ToolEffect.None, "undeclared effect allowed: " + where);
            Assert.False(
                !decision.StartsWith("Deny", StringComparison.Ordinal) && action.Phase == GoalPhase.Planning && action.Effect is not (ToolEffect.Read or ToolEffect.StateOnly) && !(action.Effect == ToolEffect.Execute && action.Tier == ContainmentTier.ReadOnly),
                "planning let something through: " + where);
        }

        Assert.Equal(7 * 5 * 6 * 2 * 2 * 2 * 2 * 4 * 3, decided);
    }

    private static IEnumerable<(PolicyState State, ActionFacts Action)> EveryCombination()
    {
        bool[] both = [false, true];
        foreach (ToolEffect effect in Enum.GetValues<ToolEffect>())
        {
            foreach (ContainmentTier tier in Enum.GetValues<ContainmentTier>())
            {
                foreach (SessionMode mode in Enum.GetValues<SessionMode>())
                {
                    foreach (bool tainted in both)
                    {
                        foreach (bool presenter in both)
                        {
                            foreach (bool reserved in both)
                            {
                                foreach (bool egress in both)
                                {
                                    foreach (DurableState durable in Enum.GetValues<DurableState>())
                                    {
                                        foreach (GoalPhase phase in (GoalPhase[])[GoalPhase.None, GoalPhase.Planning, GoalPhase.Executing])
                                        {
                                            yield return (
                                                new PolicyState(mode, tainted, presenter, reserved, []),
                                                Facts.Of(effect, tier) with { Egress = egress, DurableState = durable, Phase = phase });
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData("allow", "read", "Allow")]
    [InlineData("allow", "write", "Allow")]
    [InlineData("ask", "read", "Ask:McpTool")]
    [InlineData("allow", "unknown", "Ask:McpTool")]
    [InlineData("allow", "consequential", "Ask:McpTool")]
    public void F8_an_mcp_tool_the_owner_said_to_ask_about_or_of_any_effect_is_asked_at_every_call_whatever_the_rules(string permission, string effect, string autonomous)
    {
        ActionFacts call = Facts.Of(EffectOf(effect), ContainmentTier.ReadOnly) with { Tool = "mcp_call", Mcp = Grant(permission, effect).Facts };
        PolicyState withRule = Facts.State(SessionMode.Autonomous) with { Rules = [new PolicyRule("mcp_call", [])] };

        Assert.Equal(autonomous, Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Autonomous), call)));
        Assert.Equal(autonomous, Facts.Text(PolicyEngine.Decide(withRule, call)));
        Assert.Equal(string.Equals(autonomous, "Allow", StringComparison.Ordinal) ? "Allow" : "Deny:Headless", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Autonomous) with { PresenterAttached = false }, call)));
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Autonomous), call with { Mcp = null })));
    }

    [Theory]
    [InlineData("read", "Allow")]
    [InlineData("write", "Deny:PlanningPhase")]
    [InlineData("unknown", "Deny:PlanningPhase")]
    [InlineData("consequential", "Deny:PlanningPhase")]
    public void F3_while_a_goal_is_planned_an_mcp_tool_runs_only_when_its_effect_is_read(string effect, string expected)
    {
        // Execute in T1 is otherwise permitted while planning; an MCP tool's effect decides instead.
        ActionFacts call = Facts.Of(EffectOf(effect), ContainmentTier.ReadOnly) with { Tool = "mcp_call", Phase = GoalPhase.Planning, Mcp = Grant("allow", effect).Facts };

        Assert.Equal(expected, Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Autonomous), call)));
        Assert.Equal(expected, Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Interactive), call)));
    }

    [Fact]
    public void F2_a_tainted_session_asks_before_an_mcp_tool_of_a_t3_server_even_when_its_permission_allows()
    {
        ActionFacts call = Facts.Of(ToolEffect.Read, ContainmentTier.WriteNet) with { Tool = "mcp_call", Mcp = Grant("allow", "read").Facts };

        Assert.Equal("Ask:TaintedEgress", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Autonomous) with { Tainted = true }, call)));
        Assert.Equal("Ask:NetworkTier", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.Autonomous), call)));
    }

    [Theory]
    [InlineData(SessionMode.Autonomous)]
    [InlineData(SessionMode.Interactive)]
    public void F9_a_write_to_a_service_off_the_machine_is_asked_at_every_call_whatever_the_rules(SessionMode mode)
    {
        // github's issue_comment and pr_create (plan revision 114, C13; P7.4 contract 8, "always ask").
        ActionFacts write = Facts.Of(ToolEffect.Network, ContainmentTier.ReadOnly) with { Tool = "github", Egress = true, ExternalWrite = true };
        PolicyState withRule = Facts.State(mode) with { Rules = [new PolicyRule("github", [])] };

        Assert.Equal("Ask:ExternalWrite", Facts.Text(PolicyEngine.Decide(Facts.State(mode), write)));
        Assert.Equal("Ask:ExternalWrite", Facts.Text(PolicyEngine.Decide(withRule, write)));
        Assert.Equal("Deny:Headless", Facts.Text(PolicyEngine.Decide(withRule with { PresenterAttached = false }, write)));
        Assert.Equal("Ask:TaintedEgress", Facts.Text(PolicyEngine.Decide(withRule with { Tainted = true }, write)));
        Assert.Equal("Deny:PlanningPhase", Facts.Text(PolicyEngine.Decide(withRule, write with { Phase = GoalPhase.Planning })));

        // A read of the same tool is the mode table's question, which a rule turns into permission.
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(withRule, write with { ExternalWrite = false })));
    }

    private static ToolEffect EffectOf(string effect) => string.Equals(effect, "read", StringComparison.Ordinal) ? ToolEffect.Read : ToolEffect.Execute;

    private static Ag1.Domain.Mcp.McpGrant Grant(string permission, string effect) =>
        new("fixture", "echo", Ag1.Domain.Primitives.Sha256Digest.Compute("identity"u8), Ag1.Domain.Primitives.Sha256Digest.Compute("metadata"u8), permission, effect, "stdio", ContainmentTier.ReadOnly);
}
