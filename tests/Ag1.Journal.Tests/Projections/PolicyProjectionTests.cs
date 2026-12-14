using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The policy stream of journal schema 3 (design spec §7.6, P3.4 contract 11): there is one policy, and every
/// change to it is an event that names the revision it leads to.
/// </summary>
public sealed class PolicyProjectionTests : OpenJournalTest
{
    private static readonly PolicyDocument Default = PolicyDocument.Default;

    [Fact]
    public async Task Until_the_first_policy_event_the_policy_is_the_default()
    {
        await using JournalReader reader = Journal.OpenReader();

        PolicyDocument policy = await reader.GetPolicyAsync(Ct);

        Assert.Equal(Default.Revision, policy.Revision);
        Assert.Equal(SessionMode.Interactive, policy.Mode);
        Assert.Empty(policy.Rules);
        Assert.Equal(StreamVersion.Empty, await reader.GetStreamVersionAsync(StreamId.Policy, Ct));
    }

    [Fact]
    public async Task Mode_and_rules_are_read_back_as_the_document_the_events_describe()
    {
        PolicyDocument autonomous = Default.WithMode(SessionMode.Autonomous);
        PolicyDocument withDocs = autonomous.WithRule(PolicyStream.Docs);
        PolicyDocument withBoth = withDocs.WithRule(PolicyStream.Build);

        await PolicyStream.AppendAsync(
            Journal,
            Writer,
            PolicyStream.Mode(Default, SessionMode.Autonomous),
            PolicyStream.Add(autonomous, PolicyStream.Docs),
            PolicyStream.Add(withDocs, PolicyStream.Build));
        PolicyDocument stored = await PolicyAsync();
        await PolicyStream.AppendAsync(Journal, Writer, PolicyStream.Remove(withBoth, PolicyStream.Docs));
        PolicyDocument afterRemoval = await PolicyAsync();

        Assert.Equal(withBoth.Revision, stored.Revision);
        Assert.Equal(SessionMode.Autonomous, stored.Mode);
        Assert.Equal(withBoth.Rules, stored.Rules);
        Assert.Equal(withBoth.WithoutRule(PolicyStream.Docs).Revision, afterRemoval.Revision);
        Assert.Equal(PolicyStream.Build, Assert.Single(afterRemoval.Rules));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Rules_are_a_set_the_order_they_were_added_in_does_not_matter()
    {
        PolicyDocument buildFirst = Default.WithRule(PolicyStream.Build);

        await PolicyStream.AppendAsync(Journal, Writer, PolicyStream.Add(Default, PolicyStream.Build), PolicyStream.Add(buildFirst, PolicyStream.Docs));

        Assert.Equal(Default.WithRule(PolicyStream.Docs).WithRule(PolicyStream.Build).Revision, (await PolicyAsync()).Revision);
    }

    [Fact]
    public async Task An_event_must_name_the_revision_the_policy_has_after_it()
    {
        PolicyRevision readOnly = Default.WithMode(SessionMode.ReadOnly).Revision;

        await RejectedPolicyAsync(ErrorCodes.PayloadInvalid, new PolicyModeChanged(SessionMode.ReadOnly, Default.Revision));
        await RejectedPolicyAsync(ErrorCodes.PayloadInvalid, new PolicyRuleAdded(PolicyRuleData.From(PolicyStream.Docs), readOnly));
        await RejectedPolicyAsync(
            ErrorCodes.PayloadInvalid,
            PolicyStream.Mode(Default, SessionMode.ReadOnly),
            new PolicyRuleAdded(PolicyRuleData.From(PolicyStream.Docs), Default.WithRule(PolicyStream.Docs).Revision));

        Assert.Equal(Default.Revision, (await PolicyAsync()).Revision);
    }

    [Fact]
    public async Task An_event_that_would_change_nothing_is_refused()
    {
        PolicyDocument policy = Default.WithRule(PolicyStream.Docs);
        await PolicyStream.AppendAsync(Journal, Writer, PolicyStream.Add(Default, PolicyStream.Docs));

        await RejectedPolicyAsync(ErrorCodes.PreconditionViolated, PolicyStream.Mode(policy, SessionMode.Interactive));
        await RejectedPolicyAsync(ErrorCodes.PreconditionViolated, PolicyStream.Add(policy, PolicyStream.Docs));
        await RejectedPolicyAsync(ErrorCodes.PreconditionViolated, PolicyStream.Remove(policy, PolicyStream.Build));

        Assert.Equal(policy.Revision, (await PolicyAsync()).Revision);
    }

    [Fact]
    public async Task A_malformed_mode_or_rule_is_refused()
    {
        PolicyRevision any = Default.Revision;
        string controlCharacter = "a" + (char)0x1F + "b";

        await RejectedPolicyAsync(ErrorCodes.PayloadInvalid, new PolicyModeChanged(SessionMode.None, any));
        await RejectedPolicyAsync(ErrorCodes.PayloadInvalid, new PolicyRuleAdded(new PolicyRuleData(string.Empty, []), any));
        await RejectedPolicyAsync(ErrorCodes.PayloadInvalid, new PolicyRuleAdded(new PolicyRuleData(controlCharacter, []), any));
        await RejectedPolicyAsync(ErrorCodes.PayloadInvalid, new PolicyRuleAdded(new PolicyRuleData("write", [new PolicyPredicateData("path", PredicateKind.None, "x")]), any));
        await RejectedPolicyAsync(ErrorCodes.PayloadInvalid, new PolicyRuleAdded(new PolicyRuleData("write", [new PolicyPredicateData("path", PredicateKind.Equal, controlCharacter)]), any));
        await RejectedPolicyAsync(ErrorCodes.PayloadInvalid, new PolicyRuleAdded(new PolicyRuleData("write", [new PolicyPredicateData(string.Empty, PredicateKind.Equal, "x")]), any));
    }

    [Fact]
    public async Task A_rule_keeps_every_legal_character_through_the_projection_and_a_restart()
    {
        var odd = new PolicyRule("shell", [new ArgumentPredicate("cwd", PredicateKind.Equal, string.Empty), new ArgumentPredicate("shell", PredicateKind.Prefix, "a b|c\\d'e;é→,=")]);
        var bare = new PolicyRule("ls", []);
        PolicyDocument expected = Default.WithRule(odd).WithRule(bare);

        await PolicyStream.AppendAsync(Journal, Writer, PolicyStream.Add(Default, odd), PolicyStream.Add(Default.WithRule(odd), bare));
        await ReopenAsync();

        PolicyDocument stored = await PolicyAsync();
        Assert.Equal(expected.Revision, stored.Revision);
        Assert.Equal(expected.Rules, stored.Rules);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_policy_stream_goes_on_after_a_restart()
    {
        PolicyDocument policy = Default.WithMode(SessionMode.ReadOnly).WithRule(PolicyStream.Docs);
        await PolicyStream.AppendAsync(Journal, Writer, PolicyStream.Mode(Default, SessionMode.ReadOnly), PolicyStream.Add(Default.WithMode(SessionMode.ReadOnly), PolicyStream.Docs));

        await ReopenAsync();
        await PolicyStream.AppendAsync(Journal, Writer, PolicyStream.Remove(policy, PolicyStream.Docs));

        await using JournalReader reader = Journal.OpenReader();
        Assert.Equal(Default.WithMode(SessionMode.ReadOnly).Revision, (await reader.GetPolicyAsync(Ct)).Revision);
        Assert.Equal(new StreamVersion(3), await reader.GetStreamVersionAsync(StreamId.Policy, Ct));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Policy_events_belong_on_the_policy_stream_and_only_they_do()
    {
        await RejectedAsync(ErrorCodes.BatchInvalid, PolicyStream.Mode(Default, SessionMode.Autonomous));
        await RejectedPolicyAsync(ErrorCodes.BatchInvalid, new SessionClosed());
        await RejectedPolicyAsync(ErrorCodes.BatchInvalid, new EpochClosed(1));
    }

    private Task<Ag1Exception> RejectedPolicyAsync(ErrorCode code, params EventPayload[] payloads) =>
        JournalAssert.RejectedAsync(Journal, code, () => PolicyStream.AppendAsync(Journal, Writer, payloads));

    private async Task<PolicyDocument> PolicyAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.GetPolicyAsync(Ct);
    }
}
