using Ag1.Domain.Authority;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// Windows Hello in the policy (P6.4 contract 6; plan revision 92, C36): off by default and then no part of the revision, so
/// every policy keeps the revision it had; on, a revision of its own; kept by every other change; a step of a change only
/// when it changes something; and part of a change's digest only when the change names it.
/// </summary>
public sealed class HelloPolicyTests
{
    [Fact]
    public void Off_is_no_part_of_the_revision_and_on_is_kept_by_every_other_change()
    {
        PolicyDocument plain = PolicyDocument.Default;
        PolicyDocument on = plain.WithHello(true);
        var rule = new PolicyRule("read", []);

        Assert.False(plain.HelloRequired);
        Assert.Equal(plain.Revision, PolicyDocument.Create(SessionMode.Interactive, [], helloRequired: false).Revision);
        Assert.NotEqual(plain.Revision, on.Revision);
        Assert.Equal(plain.Revision, on.WithHello(false).Revision);
        Assert.True(on.WithMode(SessionMode.Autonomous).HelloRequired);
        Assert.True(on.WithRule(rule).HelloRequired);
        Assert.True(on.WithRule(rule).WithoutRule(rule).HelloRequired);
        Assert.True(on.WithEgress(EgressAllowEntry.Create("example.com")).HelloRequired);
    }

    [Fact]
    public void A_change_has_a_hello_step_only_when_it_changes_it_and_names_it_in_its_digest_only_then()
    {
        var turnOn = new PolicyChange(null, [], [], [], [], HelloRequired: true);
        var keep = new PolicyChange(null, [], [], [], [], HelloRequired: false);
        var modeOnly = new PolicyChange(SessionMode.Autonomous, [], [], [], []);

        PolicyStep step = Assert.Single(turnOn.Steps(PolicyDocument.Default));
        Assert.Equal((PolicyStepKind.Hello, true), (step.Kind, step.After.HelloRequired));
        Assert.Empty(keep.Steps(PolicyDocument.Default));

        PolicyRevision before = PolicyDocument.Default.Revision;
        PolicyRevision after = step.After.Revision;
        Assert.NotEqual(ControlDigests.PolicySet(before, turnOn, after), ControlDigests.PolicySet(before, keep, after));
        Assert.Equal(ControlDigests.PolicySet(before, modeOnly, after), ControlDigests.PolicySet(before, modeOnly with { HelloRequired = null }, after));
    }
}
