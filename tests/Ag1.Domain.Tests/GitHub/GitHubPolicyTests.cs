using Ag1.Domain.Containment;
using Ag1.Domain.GitHub;
using Ag1.Domain.Policy;
using Ag1.Domain.Tests.Policy;

namespace Ag1.Domain.Tests.GitHub;

/// <summary>
/// The policy's GitHub branch (<see cref="PolicyEngine"/>, 2026-12-03): with the table's facts on the action, the access level and the
/// taint decide in place of F-2 and F-9, a user rule answers none of its questions, the fixed denials still come first, and with nobody
/// to ask a question is a denial.
/// </summary>
public sealed class GitHubPolicyTests
{
    /// <summary>Level, the table's setting, tainted, writes, watched, somebody to ask; then the decision.</summary>
    public static TheoryData<SessionMode, GitHubClassSetting, bool, bool, bool, bool, string> Table => new()
    {
        // The table allows: Standard, Autonomous and Full access run; Locked down asks.
        { SessionMode.Standard, GitHubClassSetting.Allowed, false, true, true, true, "Allow" },
        { SessionMode.FullAccess, GitHubClassSetting.Allowed, false, true, true, true, "Allow" },
        { SessionMode.Autonomous, GitHubClassSetting.Allowed, false, true, true, true, "Allow" },
        { SessionMode.Standard, GitHubClassSetting.Allowed, false, false, false, true, "Allow" },
        { SessionMode.Interactive, GitHubClassSetting.Allowed, false, false, false, true, "Ask:ModeRequiresApproval" },
        { SessionMode.Interactive, GitHubClassSetting.Allowed, false, true, false, true, "Ask:ModeRequiresApproval" },

        // The table asks first: in every level.
        { SessionMode.Standard, GitHubClassSetting.Ask, false, true, false, true, "Ask:GitHubAskFirst" },
        { SessionMode.FullAccess, GitHubClassSetting.Ask, false, true, false, true, "Ask:GitHubAskFirst" },
        { SessionMode.Autonomous, GitHubClassSetting.Ask, false, true, false, true, "Ask:GitHubAskFirst" },
        { SessionMode.Interactive, GitHubClassSetting.Ask, false, true, false, true, "Ask:ModeRequiresApproval" },

        // The guard after untrusted content: a write somewhere it watches asks in every level; a read, or a write it does not watch, runs.
        { SessionMode.Standard, GitHubClassSetting.Allowed, true, true, true, true, "Ask:GitHubOtherRepository" },
        { SessionMode.FullAccess, GitHubClassSetting.Allowed, true, true, true, true, "Ask:GitHubOtherRepository" },
        { SessionMode.Autonomous, GitHubClassSetting.Allowed, true, true, true, true, "Ask:GitHubOtherRepository" },
        { SessionMode.FullAccess, GitHubClassSetting.Allowed, true, true, false, true, "Allow" },
        { SessionMode.FullAccess, GitHubClassSetting.Allowed, true, false, true, true, "Allow" },
        { SessionMode.Standard, GitHubClassSetting.Allowed, true, false, true, true, "Allow" },
        { SessionMode.Standard, GitHubClassSetting.Ask, true, true, true, true, "Ask:GitHubAskFirst" },
        { SessionMode.Interactive, GitHubClassSetting.Allowed, true, true, true, true, "Ask:ModeRequiresApproval" },

        // With nobody to ask, a question is a denial; what runs still runs.
        { SessionMode.Standard, GitHubClassSetting.Ask, false, true, false, false, "Deny:Headless" },
        { SessionMode.FullAccess, GitHubClassSetting.Allowed, true, true, true, false, "Deny:Headless" },
        { SessionMode.Interactive, GitHubClassSetting.Allowed, false, false, false, false, "Deny:Headless" },
        { SessionMode.FullAccess, GitHubClassSetting.Allowed, false, true, true, false, "Allow" },
        { SessionMode.Standard, GitHubClassSetting.Allowed, true, true, false, false, "Allow" },

        // The read-only levels reach no network: the mode table's denial stands.
        { SessionMode.ReadOnly, GitHubClassSetting.Allowed, false, false, false, true, "Deny:ReadOnlyMode" },
        { SessionMode.ReadOnly, GitHubClassSetting.Ask, true, true, true, true, "Deny:ReadOnlyMode" },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void The_level_and_the_taint_decide_what_the_table_lets_through(SessionMode mode, GitHubClassSetting setting, bool tainted, bool write, bool watched, bool presenter, string expected)
    {
        PolicyState state = Facts.State(mode) with { Tainted = tainted, PresenterAttached = presenter };

        PolicyDecision decision = PolicyEngine.Decide(state, GitHubAction(new GitHubFacts(setting, write, watched)));

        Assert.Equal(expected, Facts.Text(decision));
    }

    [Fact]
    public void The_table_replaces_the_question_about_every_external_write_and_the_tainted_egress_rule()
    {
        ActionFacts withTable = GitHubAction(new GitHubFacts(GitHubClassSetting.Allowed, Write: true, Watched: false));
        ActionFacts withoutTable = withTable with { GitHub = null };
        PolicyState tainted = Facts.State(SessionMode.Standard) with { Tainted = true };

        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(tainted, withTable)));
        Assert.Equal("Ask:TaintedEgress", Facts.Text(PolicyEngine.Decide(tainted, withoutTable)));
        Assert.Equal("Ask:ExternalWrite", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.FullAccess), withoutTable)));
    }

    [Fact]
    public void A_user_rule_answers_none_of_the_tables_questions()
    {
        PolicyState withRule = Facts.State(SessionMode.Standard) with { Rules = [new PolicyRule("github", [])] };
        PolicyState lockedWithRule = Facts.State(SessionMode.Interactive) with { Rules = [new PolicyRule("github", [])] };

        Assert.Equal("Ask:GitHubAskFirst", Facts.Text(PolicyEngine.Decide(withRule, GitHubAction(new GitHubFacts(GitHubClassSetting.Ask, true, false)))));
        Assert.Equal("Ask:GitHubOtherRepository", Facts.Text(PolicyEngine.Decide(withRule with { Tainted = true }, GitHubAction(new GitHubFacts(GitHubClassSetting.Allowed, true, true)))));
        Assert.Equal("Ask:ModeRequiresApproval", Facts.Text(PolicyEngine.Decide(lockedWithRule, GitHubAction(new GitHubFacts(GitHubClassSetting.Allowed, false, false)))));
    }

    [Fact]
    public void The_fixed_denials_still_come_first()
    {
        ActionFacts action = GitHubAction(new GitHubFacts(GitHubClassSetting.Allowed, Write: true, Watched: false));

        Assert.Equal("Deny:PlanningPhase", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.FullAccess), action with { Phase = GoalPhase.Planning })));
        Assert.Equal("Deny:VerificationBudgetOnly", Facts.Text(PolicyEngine.Decide(Facts.State(SessionMode.FullAccess) with { OnlyVerificationRemains = true }, action)));
    }

    [Fact]
    public void The_decision_and_the_policy_agree_on_the_reason_to_ask()
    {
        foreach (SessionMode mode in (SessionMode[])[SessionMode.Interactive, SessionMode.Standard, SessionMode.FullAccess, SessionMode.Autonomous])
        {
            foreach (GitHubClassSetting setting in (GitHubClassSetting[])[GitHubClassSetting.Allowed, GitHubClassSetting.Ask])
            {
                foreach (bool tainted in (bool[])[false, true])
                {
                    foreach (bool write in (bool[])[false, true])
                    {
                        foreach (bool watched in (bool[])[false, true])
                        {
                            var facts = new GitHubFacts(setting, write, watched);
                            AskReason? reason = GitHubDecision.Question(mode, tainted, facts);
                            string expected = reason is { } why ? $"Ask:{why}" : "Allow";

                            Assert.Equal(expected, Facts.Text(PolicyEngine.Decide(Facts.State(mode) with { Tainted = tainted }, GitHubAction(facts))));
                        }
                    }
                }
            }
        }
    }

    /// <summary>The <c>github</c> tool's action as the Kernel puts it to the policy: a network call that can send data out.</summary>
    private static ActionFacts GitHubAction(GitHubFacts facts) =>
        Facts.Of(ToolEffect.Network, ContainmentTier.ReadOnly, "github") with { Egress = true, ExternalWrite = facts.Write, GitHub = facts };
}
