using Ag1.Domain.Ids;

namespace Ag1.Domain.Tests.Ids;

/// <summary>Type-erased access to one identifier type, so one test body can cover all twenty-one.</summary>
public sealed record IdProbe(string Name, string Prefix, Func<UInt128, string> Format, Func<string?, (bool Ok, UInt128 Value)> TryParse, Func<string, UInt128> Parse)
{
    public static IReadOnlyList<IdProbe> All { get; } =
    [
        For<SessionId>(), For<WorkspaceId>(), For<GoalId>(), For<TurnId>(), For<OperationId>(), For<ApprovalId>(),
        For<TicketId>(), For<EventId>(), For<ArtifactId>(), For<EpisodeId>(), For<MemoryId>(), For<CapabilityId>(),
        For<SubagentId>(), For<JobId>(), For<VerificationId>(), For<LedgerEntryId>(), For<TaskEntryId>(), For<TodoItemId>(),
        For<PlanId>(), For<ReservationId>(), For<CompactionId>(),
    ];

    public override string ToString() => Name;

    private static IdProbe For<T>()
        where T : struct, ITypedId<T> =>
        new(
            typeof(T).Name,
            T.Prefix,
            static value => TypedId.Format(T.FromValue(value)),
            static text => TypedId.TryParse(text, out T id) ? (true, id.Value) : (false, default),
            static text => TypedId.Parse<T>(text).Value);
}
