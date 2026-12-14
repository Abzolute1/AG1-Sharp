using System.Buffers;
using System.Text.Json;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Policy;

/// <summary>
/// The policy a session runs under: its mode, the user's rules and the origins tools may reach through the
/// Host (design spec §7.6). Its revision is the SHA-256 of its canonical JSON form, so any change to it is a
/// different policy and voids outstanding approvals. The rules and the origins are sets: each is kept in one
/// fixed order without duplicates, whatever order it was added in. The canonical form names the origins only
/// when there are any, so a policy without them has the revision it had before origins existed.
/// </summary>
public sealed record PolicyDocument
{
    private const int MaxNameLength = 256;
    private const int MaxValueLength = 4_096;

    private PolicyDocument(SessionMode mode, IReadOnlyList<PolicyRule> rules, IReadOnlyList<EgressAllowEntry> egress, bool helloRequired)
    {
        Mode = mode;
        Rules = rules;
        Egress = egress;
        HelloRequired = helloRequired;
        Revision = ComputeRevision(mode, rules, egress, helloRequired);
    }

    /// <summary>
    /// The policy a journal starts from: interactive (Locked down), with no rules. Every policy event is computed on it, so it never
    /// changes. A journal whose user never chose a mode is given <see cref="DefaultMode"/> by the Host when it opens the journal
    /// (2026-12-03), as a journaled <c>policy.mode_changed</c>.
    /// </summary>
    public static PolicyDocument Default { get; } = Create(SessionMode.Interactive, []);

    /// <summary>The access level a user has until they choose one: Standard (the owner's decision of 2026-12-03).</summary>
    public const SessionMode DefaultMode = SessionMode.Standard;

    /// <summary>The session's mode.</summary>
    public SessionMode Mode { get; }

    /// <summary>The user's rules, in canonical order.</summary>
    public IReadOnlyList<PolicyRule> Rules { get; }

    /// <summary>The <c>egress</c> list: the origins a tool may reach through the Host without having been shown to an approver, in order of host.</summary>
    public IReadOnlyList<EgressAllowEntry> Egress { get; }

    /// <summary>
    /// Whether an approval outside containment or of the Host's own settings also needs Windows Hello (P6.4 contract 6;
    /// plan revision 92, C36). Off by default.
    /// </summary>
    public bool HelloRequired { get; }

    /// <summary>The digest that identifies exactly this policy.</summary>
    public PolicyRevision Revision { get; }

    /// <summary>Creates a policy from a mode, rules and origins given in any order.</summary>
    /// <exception cref="MalformedValueException">The mode is not one of the five, or a rule is malformed.</exception>
    public static PolicyDocument Create(SessionMode mode, IEnumerable<PolicyRule> rules, IEnumerable<EgressAllowEntry>? egress = null, bool helloRequired = false)
    {
        if (!SessionModes.IsKnown(mode))
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, "A policy names one of the access levels: standard, full-access, locked-down, autonomous or read-only.");
        }

        var ordered = new SortedDictionary<string, PolicyRule>(StringComparer.Ordinal);
        foreach (PolicyRule rule in rules)
        {
            PolicyRule normal = Normalize(rule);
            ordered[SortKey(normal)] = normal;
        }

        var origins = new SortedDictionary<string, EgressAllowEntry>(StringComparer.Ordinal);
        foreach (EgressAllowEntry entry in egress ?? [])
        {
            origins[entry.Host] = entry;
        }

        return new PolicyDocument(mode, [.. ordered.Values], [.. origins.Values], helloRequired);
    }

    /// <summary>The same policy with another mode.</summary>
    public PolicyDocument WithMode(SessionMode mode) => Create(mode, Rules, Egress, HelloRequired);

    /// <summary>The same policy with Windows Hello required or not (C36).</summary>
    public PolicyDocument WithHello(bool required) => Create(Mode, Rules, Egress, required);

    /// <summary>The same policy with <paramref name="rule"/> added; adding a rule it already has changes nothing.</summary>
    public PolicyDocument WithRule(PolicyRule rule) => Create(Mode, [.. Rules, rule], Egress, HelloRequired);

    /// <summary>The same policy with <paramref name="entry"/> on its egress list; adding one it already has changes nothing.</summary>
    public PolicyDocument WithEgress(EgressAllowEntry entry) => Create(Mode, Rules, [.. Egress, entry], HelloRequired);

    /// <summary>The same policy without <paramref name="entry"/>; removing one it does not have changes nothing.</summary>
    public PolicyDocument WithoutEgress(EgressAllowEntry entry) => Create(Mode, Rules, Egress.Where(existing => !existing.Equals(entry)), HelloRequired);

    /// <summary>Whether the egress list has an entry for <paramref name="host"/>.</summary>
    public bool AllowsEgressTo(string host) => Egress.Any(entry => entry.Matches(host));

    /// <summary>The same policy without <paramref name="rule"/>; removing a rule it does not have changes nothing.</summary>
    public PolicyDocument WithoutRule(PolicyRule rule)
    {
        PolicyRule normal = Normalize(rule);
        return Create(Mode, Rules.Where(existing => !existing.Equals(normal)), Egress, HelloRequired);
    }

    /// <inheritdoc />
    public bool Equals(PolicyDocument? other) => other is not null && Revision == other.Revision;

    /// <inheritdoc />
    public override int GetHashCode() => Revision.GetHashCode();

    /// <summary>A rule with its predicates in one fixed order and without duplicates.</summary>
    private static PolicyRule Normalize(PolicyRule rule)
    {
        RequireText(rule.Tool, MaxNameLength, "A rule names a tool.");
        var predicates = new SortedDictionary<string, ArgumentPredicate>(StringComparer.Ordinal);
        foreach (ArgumentPredicate predicate in rule.Predicates)
        {
            RequireText(predicate.Argument, MaxNameLength, "A predicate names an argument.");
            if (predicate.Kind is not (PredicateKind.Equal or PredicateKind.Prefix) || predicate.Value.Length > MaxValueLength || predicate.Value.Any(char.IsControl))
            {
                throw new MalformedValueException(ErrorCodes.TextMalformed, "A predicate compares for equality or prefix with a value of at most 4,096 characters and no control character.");
            }

            predicates[$"{predicate.Argument}\0{(int)predicate.Kind}\0{predicate.Value}"] = predicate;
        }

        return new PolicyRule(rule.Tool, [.. predicates.Values]);
    }

    private static string SortKey(PolicyRule rule) =>
        rule.Tool + "\0" + string.Join('\0', rule.Predicates.Select(static predicate => $"{predicate.Argument}\0{(int)predicate.Kind}\0{predicate.Value}"));

    private static void RequireText(string text, int maxLength, string message)
    {
        if (string.IsNullOrEmpty(text) || text.Length > maxLength || text.Any(char.IsControl))
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, message);
        }
    }

    private static PolicyRevision ComputeRevision(SessionMode mode, IReadOnlyList<PolicyRule> rules, IReadOnlyList<EgressAllowEntry> egress, bool helloRequired)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();

            // Only a list with entries is part of the canonical form: a policy without one keeps the revision it
            // had before the list existed (plan revision 8).
            if (egress.Count > 0)
            {
                writer.WriteStartArray("egress");
                foreach (EgressAllowEntry entry in egress)
                {
                    writer.WriteStartObject();
                    writer.WriteString("host", entry.Host);
                    writer.WriteNumber("port", EgressAllowEntry.Port);
                    writer.WriteString("scheme", EgressAllowEntry.Scheme);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            // Likewise Windows Hello, only when it is required (plan revision 92).
            if (helloRequired)
            {
                writer.WriteBoolean("hello", true);
            }

            writer.WriteString("mode", mode.ToString());
            writer.WriteStartArray("rules");
            foreach (PolicyRule rule in rules)
            {
                writer.WriteStartObject();
                writer.WriteStartArray("predicates");
                foreach (ArgumentPredicate predicate in rule.Predicates)
                {
                    writer.WriteStartObject();
                    writer.WriteString("argument", predicate.Argument);
                    writer.WriteString("kind", predicate.Kind.ToString());
                    writer.WriteString("value", predicate.Value);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteString("tool", rule.Tool);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        // The writer's escaping is not the canonical one, so the bytes are always passed through AG1-CJ1.
        return new PolicyRevision(Sha256Digest.Compute(CanonicalJson.Canonicalize(buffer.WrittenSpan)));
    }
}
