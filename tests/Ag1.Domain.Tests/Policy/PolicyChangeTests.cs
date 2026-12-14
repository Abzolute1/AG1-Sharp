using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// One <c>policy.set</c> as a whole (design spec P3.5 batch 3, S-P3-28): its parts in a fixed order, each step
/// leading to the next policy, and a part that changes nothing left out, so that a change that alters nothing has no
/// step and asks nothing.
/// </summary>
public sealed class PolicyChangeTests
{
    private static readonly PolicyRule Docs = new("write", [new ArgumentPredicate("path", PredicateKind.Prefix, "docs/")]);
    private static readonly EgressAllowEntry Example = EgressAllowEntry.Create("example.com");

    [Fact]
    public void The_parts_are_applied_in_a_fixed_order_and_each_step_names_the_policy_after_it()
    {
        PolicyDocument before = PolicyDocument.Default.WithEgress(Example);
        var change = new PolicyChange(SessionMode.ReadOnly, RemoveRules: [], AddRules: [Docs], RemoveEgress: [Example], AddEgress: []);

        IReadOnlyList<PolicyStep> steps = change.Steps(before);

        Assert.Equal([PolicyStepKind.Mode, PolicyStepKind.AddRule, PolicyStepKind.RemoveEgress], steps.Select(static step => step.Kind));
        PolicyDocument expected = before.WithMode(SessionMode.ReadOnly).WithRule(Docs).WithoutEgress(Example);
        Assert.Equal(expected.Revision, steps[^1].After.Revision);
        Assert.Equal(before.WithMode(SessionMode.ReadOnly).Revision, steps[0].After.Revision);
    }

    [Fact]
    public void A_change_that_alters_nothing_has_no_step()
    {
        PolicyDocument before = PolicyDocument.Default.WithRule(Docs);
        var change = new PolicyChange(before.Mode, RemoveRules: [], AddRules: [Docs], RemoveEgress: [Example], AddEgress: []);

        Assert.Empty(change.Steps(before));
    }

    [Fact]
    public void Only_the_parts_that_change_the_policy_are_steps()
    {
        var change = new PolicyChange(PolicyDocument.Default.Mode, RemoveRules: [Docs], AddRules: [], RemoveEgress: [], AddEgress: [Example]);

        PolicyStep step = Assert.Single(change.Steps(PolicyDocument.Default));

        Assert.Equal((PolicyStepKind.AddEgress, Example), (step.Kind, step.Entry));
    }
}
