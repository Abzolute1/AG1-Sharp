using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// What the turn loop does around an assembler, for tests that drive one directly: a message is recorded when
/// it is produced, and a compiled request's events are accepted before it leaves.
/// </summary>
internal static class Assembling
{
    /// <summary>The messages added since the last recording are stored and journaled, and the record applies their events.</summary>
    public static PendingRecords Record(this ContextAssembler assembler, SessionRecord record, TurnId turn)
    {
        PendingRecords pending = assembler.TakeUnrecorded(turn);
        pending.MarkStored();
        foreach (EventPayload payload in pending.Artifacts.Concat(pending.Recorded))
        {
            record.Apply(payload);
        }

        return pending;
    }

    /// <summary>The journal accepts a compiled request's events, the record applies them, and the request leaves.</summary>
    public static void Send(this ContextAssembler assembler, CompiledContext compiled, SessionRecord record)
    {
        compiled.Pending.MarkStored();
        foreach (EventPayload payload in compiled.Events)
        {
            record.Apply(payload);
        }

        assembler.MarkSent();
    }
}
