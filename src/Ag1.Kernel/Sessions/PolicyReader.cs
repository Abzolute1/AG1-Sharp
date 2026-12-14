using Ag1.Contracts.Events;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// Reads the one policy document from the policy stream (design spec §7.6). Sessions share no memory; each
/// reads the stream when it admits a turn, so a change by the user reaches every session through the journal.
/// </summary>
internal static class PolicyReader
{
    private const int PageSize = 1_000;

    /// <summary>Whether the policy stream holds a mode change: the user, or the Host's default of 2026-12-03, chose the mode.</summary>
    public static async ValueTask<bool> ModeChosenAsync(IJournalReader reader, CancellationToken cancellationToken)
    {
        StreamVersion version = StreamVersion.Empty;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await reader.ReadStreamAsync(StreamId.Policy, version, PageSize, cancellationToken).ConfigureAwait(false);
            if (page.Any(static stored => string.Equals(stored.Type, EventTypes.PolicyModeChanged, StringComparison.Ordinal)))
            {
                return true;
            }

            if (page.Count < PageSize)
            {
                return false;
            }

            version = new StreamVersion(page[^1].StreamSeq);
        }
    }

    public static async ValueTask<(PolicyDocument Policy, StreamVersion Version)> LoadAsync(IJournalReader reader, CancellationToken cancellationToken)
    {
        PolicyDocument policy = PolicyDocument.Default;
        StreamVersion version = StreamVersion.Empty;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await reader.ReadStreamAsync(StreamId.Policy, version, PageSize, cancellationToken).ConfigureAwait(false);
            foreach (JournalEvent stored in page)
            {
                policy = EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span) switch
                {
                    PolicyModeChanged changed => policy.WithMode(changed.Mode),
                    PolicyRuleAdded added => policy.WithRule(added.Rule.ToRule()),
                    PolicyRuleRemoved removed => policy.WithoutRule(removed.Rule.ToRule()),
                    PolicyEgressAdded added => policy.WithEgress(added.Entry.ToEntry()),
                    PolicyEgressRemoved removed => policy.WithoutEgress(removed.Entry.ToEntry()),
                    PolicyHelloChanged hello => policy.WithHello(hello.Required),
                    _ => policy,
                };
                version = new StreamVersion(stored.StreamSeq);
            }

            if (page.Count < PageSize)
            {
                return (policy, version);
            }
        }
    }
}
