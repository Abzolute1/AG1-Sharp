using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// The harness's own freshness checks (plan revision 38, S6) among a session's events: one contained read-only
/// <c>digest</c> run before every request that names a file. A test about the model's calls leaves them out of what it
/// counts; the checks themselves are tested where they are built.
/// </summary>
internal static class FreshnessChecks
{
    /// <summary>The events, without those of the freshness checks.</summary>
    public static IReadOnlyList<EventPayload> Without(IReadOnlyList<EventPayload> events)
    {
        var checks = new HashSet<OperationId>(events.OfType<OpProposed>().Where(static proposed => string.Equals(proposed.Kind, KernelTools.FreshnessKind, StringComparison.Ordinal)).Select(static proposed => proposed.OperationId));
        return [.. events.Where(payload => OperationOf(payload) is not { } operation || !checks.Contains(operation))];
    }

    private static OperationId? OperationOf(EventPayload payload) => payload switch
    {
        OpProposed proposed => proposed.OperationId,
        OpAuthorized authorized => authorized.OperationId,
        OpStarted started => started.OperationId,
        OpSucceeded succeeded => succeeded.OperationId,
        OpFailed failed => failed.OperationId,
        _ => null,
    };
}
