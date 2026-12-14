using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The projection rules of the policy stream (journal schema 3, and schema 4 for the egress list;
/// design spec §7.6). There is one policy. Every
/// event must change it, and must name the revision the policy has afterwards; the journal computes that
/// revision itself and refuses an event that names another.
/// </summary>
internal static class PolicyRules
{
    private const char PredicateSeparator = '\u001e';
    private const char FieldSeparator = '\u001f';

    public static void Apply(EventPayload payload, in EventContext context, JournalTables tables)
    {
        PolicyDocument before = Load(tables);
        (PolicyDocument after, PolicyRevision named) = payload switch
        {
            PolicyModeChanged changed => (Change(() => before.WithMode(changed.Mode)), changed.Revision),
            PolicyRuleAdded added => (Change(() => before.WithRule(added.Rule.ToRule())), added.Revision),
            PolicyRuleRemoved removed => (Change(() => before.WithoutRule(removed.Rule.ToRule())), removed.Revision),
            PolicyEgressAdded added => (Change(() => before.WithEgress(Entry(added.Entry))), added.Revision),
            PolicyEgressRemoved removed => (Change(() => before.WithoutEgress(Entry(removed.Entry))), removed.Revision),
            PolicyHelloChanged hello => (before.WithHello(hello.Required), hello.Revision),
            _ => throw Reject.Precondition($"'{EventRegistry.DescriptorOf(payload).Type}' is not a policy event."),
        };
        if (after.Revision == before.Revision)
        {
            throw Reject.Precondition("A policy event must change the policy.");
        }

        if (after.Revision != named)
        {
            throw Reject.InvalidPayload("The event names a revision the policy does not have after it.");
        }

        Store(before, after, context, tables);
    }

    /// <summary>The policy as the projections hold it; the default policy until the first policy event.</summary>
    public static PolicyDocument Load(JournalTables tables)
    {
        PolicyRow? row = tables.Policy.Find();
        return row is null
            ? PolicyDocument.Default
            : PolicyDocument.Create(
                row.Mode,
                tables.Policy.ListRules().Select(static rule => Decode(rule.Key)),
                tables.Policy.ListEgress().Select(static entry => EgressAllowEntry.Create(entry.Key)),
                row.HelloRequired);
    }

    /// <summary>The entry an event stores, which must be stored in the one form an entry has.</summary>
    private static EgressAllowEntry Entry(PolicyEgressData stored)
    {
        EgressAllowEntry entry = stored.ToEntry();
        return PolicyEgressData.From(entry) == stored
            ? entry
            : throw new MalformedValueException(ErrorCodes.TextMalformed, "An egress entry is stored with its host in lower case.");
    }

    private static PolicyDocument Change(Func<PolicyDocument> change)
    {
        try
        {
            return change();
        }
        catch (MalformedValueException malformed)
        {
            throw Reject.InvalidPayload(malformed.Message);
        }
    }

    private static void Store(PolicyDocument before, PolicyDocument after, in EventContext context, JournalTables tables)
    {
        var kept = before.Rules.Select(Encode).ToHashSet(StringComparer.Ordinal);
        var wanted = after.Rules.Select(Encode).ToHashSet(StringComparer.Ordinal);
        foreach (string gone in kept.Except(wanted, StringComparer.Ordinal))
        {
            tables.Policy.TryDeleteRule(gone);
        }

        foreach (string added in wanted.Except(kept, StringComparer.Ordinal))
        {
            tables.Policy.InsertRule(new PolicyRuleRow(added, context.Seq));
        }

        var listed = before.Egress.Select(static entry => entry.Host).ToHashSet(StringComparer.Ordinal);
        var allowed = after.Egress.Select(static entry => entry.Host).ToHashSet(StringComparer.Ordinal);
        foreach (string gone in listed.Except(allowed, StringComparer.Ordinal))
        {
            tables.Policy.TryDeleteEgress(gone);
        }

        foreach (string added in allowed.Except(listed, StringComparer.Ordinal))
        {
            tables.Policy.InsertEgress(new PolicyEgressRow(added, context.Seq));
        }

        tables.Policy.Upsert(new PolicyRow(after.Mode, after.Revision, context.Seq, after.HelloRequired));
    }

    /// <summary>A rule as one line of text. Names and values hold no control character, so the separators cannot occur in them.</summary>
    private static string Encode(PolicyRule rule) =>
        string.Join(PredicateSeparator, [rule.Tool, .. rule.Predicates.Select(static predicate => string.Join(FieldSeparator, predicate.Argument, predicate.Kind.ToString(), predicate.Value))]);

    private static PolicyRule Decode(string key)
    {
        string[] parts = key.Split(PredicateSeparator);
        return new PolicyRule(parts[0], [.. parts.Skip(1).Select(static part =>
        {
            string[] fields = part.Split(FieldSeparator);
            return new ArgumentPredicate(fields[0], Enum.Parse<PredicateKind>(fields[1]), fields[2]);
        })]);
    }
}
