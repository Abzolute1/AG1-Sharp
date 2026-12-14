using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Sessions;

/// <summary>One task-state entry as the Kernel knows it (P4.4 contract 2).</summary>
/// <param name="Id">The entry.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Statement">What it says.</param>
/// <param name="Confidence">How sure the model was, when it said.</param>
/// <param name="Reason">Why, when the model said.</param>
/// <param name="Sources">Its references.</param>
/// <param name="Status">Active, resolved or superseded.</param>
/// <param name="SupersededBy">The entry that replaced it, once superseded.</param>
internal sealed record TaskEntry(
    TaskEntryId Id,
    TaskEntryKind Kind,
    string Statement,
    Confidence? Confidence,
    string? Reason,
    IReadOnlyList<string> Sources,
    TaskEntryStatus Status,
    TaskEntryId? SupersededBy);
