using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>task_entries</c> projection (design spec P4.4 contract 2, schema 6).</summary>
/// <param name="EntryId">The entry.</param>
/// <param name="SessionId">The session whose task state it is.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Statement">What it says.</param>
/// <param name="Confidence">How sure the model is, when it said.</param>
/// <param name="Reason">Why, when the model said.</param>
/// <param name="Sources">Its references, as their canonical JSON array.</param>
/// <param name="Status">Whether it is active.</param>
/// <param name="SupersededBy">The entry that replaced it, for a superseded entry.</param>
/// <param name="CreatedSeq">The sequence number of its <c>task.added</c>.</param>
/// <param name="UpdatedSeq">The sequence number of its last change.</param>
public sealed record TaskEntryRow(
    TaskEntryId EntryId,
    SessionId SessionId,
    TaskEntryKind Kind,
    string Statement,
    Confidence? Confidence,
    string? Reason,
    string Sources,
    TaskEntryStatus Status,
    TaskEntryId? SupersededBy,
    Seq CreatedSeq,
    Seq UpdatedSeq);
