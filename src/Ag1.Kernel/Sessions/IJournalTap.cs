using Ag1.Contracts.Events;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// What sees a session's batches before they are appended and after (plan revision 52, T5): a child's supervisor. A
/// batch whose <see cref="BeforeAsync"/> throws is not appended.
/// </summary>
internal interface IJournalTap
{
    /// <summary>Called with each batch before it is offered to the journal.</summary>
    ValueTask BeforeAsync(IReadOnlyList<EventPayload> batch);

    /// <summary>Called with each batch once the journal has it.</summary>
    ValueTask AfterAsync(IReadOnlyList<EventPayload> batch);
}
