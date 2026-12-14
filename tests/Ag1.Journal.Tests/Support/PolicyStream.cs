using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Support;

/// <summary>Policy-stream payloads that name the revision they lead to, and a way to append them, shared by the schema-3 tests.</summary>
internal static class PolicyStream
{
    /// <summary>A rule that covers writing below <c>docs/</c>.</summary>
    public static PolicyRule Docs { get; } = new("write", [new ArgumentPredicate("path", PredicateKind.Prefix, "docs/")]);

    /// <summary>A rule that covers every shell call in one directory.</summary>
    public static PolicyRule Build { get; } = new("shell", [new ArgumentPredicate("cwd", PredicateKind.Equal, "build")]);

    public static PolicyModeChanged Mode(PolicyDocument before, SessionMode mode) => new(mode, before.WithMode(mode).Revision);

    public static PolicyRuleAdded Add(PolicyDocument before, PolicyRule rule) => new(PolicyRuleData.From(rule), before.WithRule(rule).Revision);

    public static PolicyRuleRemoved Remove(PolicyDocument before, PolicyRule rule) => new(PolicyRuleData.From(rule), before.WithoutRule(rule).Revision);

    /// <summary>Appends <paramref name="payloads"/> as one batch at the policy stream's current version.</summary>
    public static async Task<AppendReceipt> AppendAsync(TempJournal journal, IJournalWriter writer, params EventPayload[] payloads)
    {
        StreamVersion version;
        await using (JournalReader reader = journal.OpenReader())
        {
            version = await reader.GetStreamVersionAsync(StreamId.Policy, TestContext.Current.CancellationToken);
        }

        NewEvent[] events = [.. payloads.Select(payload => EventRegistry.CreateEvent(EventId.New(journal.Ids), payload))];
        return await writer.AppendAsync(new AppendBatch(StreamId.Policy, version, events), TestContext.Current.CancellationToken);
    }
}
