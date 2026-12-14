using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// Design spec §7.6: a user rule turns the mode table's question into permission for an exact tool and
/// argument match, and does nothing else. The policy's revision identifies exactly its mode and its rules.
/// </summary>
public sealed class UserRuleTests
{
    private static readonly PolicyRule WriteUnderDocs = new("write", [new ArgumentPredicate("path", PredicateKind.Prefix, "docs/")]);

    private static ActionFacts Write(string path) =>
        Facts.Of(ToolEffect.WriteWorkspace, ContainmentTier.Write, "write") with { RuleArguments = new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = path } };

    [Fact]
    public void A_matching_rule_turns_the_modes_question_into_permission()
    {
        PolicyState state = Facts.State(SessionMode.Interactive) with { Rules = [WriteUnderDocs] };

        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(state, Write("docs/readme.md"))));
        Assert.Equal("Ask:ModeRequiresApproval", Facts.Text(PolicyEngine.Decide(state, Write("src/main.cs"))));
        Assert.Equal("Ask:ModeRequiresApproval", Facts.Text(PolicyEngine.Decide(state, Write("Docs/readme.md"))));
        Assert.Equal("Ask:ModeRequiresApproval", Facts.Text(PolicyEngine.Decide(state, Write("docs/readme.md") with { Tool = "edit" })));
        Assert.Equal("Ask:ModeRequiresApproval", Facts.Text(PolicyEngine.Decide(state, Write("docs/readme.md") with { RuleArguments = new Dictionary<string, string>(StringComparer.Ordinal) })));
    }

    [Fact]
    public void Equality_needs_the_whole_value_and_every_predicate_must_hold()
    {
        var exact = new PolicyRule("shell", [new ArgumentPredicate("shell", PredicateKind.Equal, "cmd"), new ArgumentPredicate("cwd", PredicateKind.Prefix, "build")]);
        PolicyState state = Facts.State(SessionMode.Interactive) with { Rules = [exact] };
        ActionFacts Shell(string shell, string cwd) =>
            Facts.Of(ToolEffect.Execute, ContainmentTier.Write, "shell") with { RuleArguments = new Dictionary<string, string>(StringComparer.Ordinal) { ["shell"] = shell, ["cwd"] = cwd } };

        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(state, Shell("cmd", "build/out"))));
        Assert.Equal("Ask:ModeRequiresApproval", Facts.Text(PolicyEngine.Decide(state, Shell("cmd.exe", "build/out"))));
        Assert.Equal("Ask:ModeRequiresApproval", Facts.Text(PolicyEngine.Decide(state, Shell("cmd", "src"))));
        Assert.Equal("Ask:ModeRequiresApproval", Facts.Text(PolicyEngine.Decide(state, Shell("powershell", "build"))));
    }

    [Fact]
    public void A_rule_without_predicates_covers_every_call_of_its_tool_and_no_other_tool()
    {
        PolicyState state = Facts.State(SessionMode.Interactive) with { Rules = [new PolicyRule("write", [])] };

        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(state, Write("anything"))));
        Assert.Equal("Ask:ModeRequiresApproval", Facts.Text(PolicyEngine.Decide(state, Facts.Of(ToolEffect.Execute, ContainmentTier.Write, "shell"))));
    }

    [Fact]
    public void A_rule_never_changes_what_a_fixed_rule_or_a_denial_decided()
    {
        PolicyRule everything = new("write", []);
        PolicyState interactive = Facts.State(SessionMode.Interactive) with { Rules = [everything] };

        Assert.Equal("Ask:NetworkTier", Facts.Text(PolicyEngine.Decide(interactive, Write("a") with { Tier = ContainmentTier.WriteNet })));
        Assert.Equal("Ask:HostControl", Facts.Text(PolicyEngine.Decide(interactive, Write("a") with { Tier = ContainmentTier.HostControl })));
        Assert.Equal("Ask:TaintedEgress", Facts.Text(PolicyEngine.Decide(interactive with { Tainted = true }, Write("a") with { Egress = true })));
        Assert.Equal("Ask:TaintedDurableState", Facts.Text(PolicyEngine.Decide(interactive with { Tainted = true }, Write("a") with { DurableState = DurableState.Workspace })));
        Assert.Equal("Deny:ReadOnlyMode", Facts.Text(PolicyEngine.Decide(interactive with { Mode = SessionMode.ReadOnly }, Write("a"))));
        Assert.Equal("Deny:PlanningPhase", Facts.Text(PolicyEngine.Decide(interactive, Write("a") with { Phase = GoalPhase.Planning })));
        Assert.Equal("Deny:VerificationBudgetOnly", Facts.Text(PolicyEngine.Decide(interactive with { OnlyVerificationRemains = true }, Write("a"))));
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(interactive with { PresenterAttached = false }, Write("a"))));
    }

    [Fact]
    public void The_revision_identifies_the_mode_and_the_set_of_rules_whatever_their_order()
    {
        var other = new PolicyRule("shell", [new ArgumentPredicate("shell", PredicateKind.Equal, "cmd")]);
        PolicyDocument document = PolicyDocument.Create(SessionMode.Interactive, [WriteUnderDocs, other]);
        PolicyDocument reordered = PolicyDocument.Create(SessionMode.Interactive, [other, WriteUnderDocs, other]);

        Assert.Equal(document, reordered);
        Assert.Equal(document.Revision, reordered.Revision);
        Assert.Equal(2, reordered.Rules.Count);
        Assert.NotEqual(document.Revision, document.WithMode(SessionMode.Autonomous).Revision);
        Assert.NotEqual(document.Revision, document.WithoutRule(other).Revision);
        Assert.Equal(document.Revision, document.WithoutRule(other).WithRule(other).Revision);
        Assert.Equal(document.Revision, document.WithRule(other).Revision);
        Assert.Equal(document.Revision, document.WithoutRule(new PolicyRule("never-added", [])).Revision);
        Assert.NotEqual(document.Revision, document.WithRule(new PolicyRule("write", [new ArgumentPredicate("path", PredicateKind.Equal, "docs/")])).Revision);
        Assert.Equal(PolicyDocument.Create(SessionMode.ReadOnly, []).Revision, PolicyDocument.Create(SessionMode.ReadOnly, []).Revision);
        Assert.StartsWith("sha256:", document.Revision.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_rules_predicates_are_a_set_too()
    {
        var one = new PolicyRule("shell", [new ArgumentPredicate("shell", PredicateKind.Equal, "cmd"), new ArgumentPredicate("cwd", PredicateKind.Prefix, "a")]);
        var two = new PolicyRule("shell", [new ArgumentPredicate("cwd", PredicateKind.Prefix, "a"), new ArgumentPredicate("shell", PredicateKind.Equal, "cmd"), new ArgumentPredicate("cwd", PredicateKind.Prefix, "a")]);

        Assert.Equal(PolicyDocument.Create(SessionMode.Interactive, [one]).Revision, PolicyDocument.Create(SessionMode.Interactive, [two]).Revision);
        Assert.Single(PolicyDocument.Create(SessionMode.Interactive, [one, two]).Rules);
    }

    [Fact]
    public void A_malformed_policy_is_rejected()
    {
        Assert.Throws<MalformedValueException>(() => PolicyDocument.Create(SessionMode.None, []));
        Assert.Throws<MalformedValueException>(() => PolicyDocument.Create((SessionMode)42, []));
        Assert.Throws<MalformedValueException>(() => PolicyDocument.Create(SessionMode.Interactive, [new PolicyRule(string.Empty, [])]));
        Assert.Throws<MalformedValueException>(() => PolicyDocument.Create(SessionMode.Interactive, [new PolicyRule("write\n", [])]));
        Assert.Throws<MalformedValueException>(() => PolicyDocument.Create(SessionMode.Interactive, [new PolicyRule("write", [new ArgumentPredicate(string.Empty, PredicateKind.Equal, "x")])]));
        Assert.Throws<MalformedValueException>(() => PolicyDocument.Create(SessionMode.Interactive, [new PolicyRule("write", [new ArgumentPredicate("path", PredicateKind.None, "x")])]));
        Assert.Throws<MalformedValueException>(() => PolicyDocument.Create(SessionMode.Interactive, [new PolicyRule("write", [new ArgumentPredicate("path", PredicateKind.Prefix, new string('x', 4_097))])]));
    }
}
