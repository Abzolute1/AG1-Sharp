namespace Ag1.Journal.Rows;

/// <summary>
/// One column of a row that the rebuild compares on its own (schema 6): a session's active goal, the goal an
/// operation runs under, or how an operation's undo ended.
/// </summary>
/// <param name="Owner">The session or the operation, in text form.</param>
/// <param name="Value">The column's value in text form; null when there is none.</param>
public sealed record RowLink(string Owner, string? Value);
