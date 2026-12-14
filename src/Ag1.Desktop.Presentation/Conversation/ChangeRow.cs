using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// One file of a turn's change card (plan revision 81, design notes C26), as <c>conversation.read</c>
/// derived it from the turn's receipts.
/// </summary>
/// <param name="Path">The file, relative to the workspace root.</param>
/// <param name="Kind">One of <see cref="ChangeKinds"/>.</param>
/// <param name="Changes">How many calls changed it.</param>
/// <param name="Added">The lines added, when known.</param>
/// <param name="Removed">The lines removed, when known.</param>
public sealed record ChangeRow(string Path, string Kind, int Changes, int? Added, int? Removed)
{
    /// <summary>What the turn did to it, in words.</summary>
    public string KindWord => Kind switch
    {
        ChangeKinds.Created => "Created",
        ChangeKinds.Deleted => "Deleted",
        ChangeKinds.Unchanged => "Back as it was",
        ChangeKinds.Uncertain => "May have changed",
        _ => "Edited",
    };

    /// <summary>Whether the change needs a second look: a call that changed it failed part way.</summary>
    public bool IsUncertain => string.Equals(Kind, ChangeKinds.Uncertain, StringComparison.Ordinal);

    /// <summary>Its lines, for example <c>+12 −3</c>; empty when they are not known.</summary>
    public string Lines => Added is { } added && Removed is { } removed ? ChangeText.Lines(added, removed) : string.Empty;

    /// <summary>How many times it changed, when more than once.</summary>
    public string Times => Changes > 1 ? string.Create(CultureInfo.CurrentCulture, $"changed {Changes} times") : string.Empty;

    /// <summary>Whether <see cref="Times"/> shows.</summary>
    public bool HasTimes => Changes > 1;

    /// <summary>What a screen reader says for the row.</summary>
    public string AccessibleName
    {
        get
        {
            var parts = new List<string> { $"{KindWord} {Path}" };
            if (Added is { } added && Removed is { } removed)
            {
                parts.Add(string.Create(CultureInfo.CurrentCulture, $"{added} {(added == 1 ? "line" : "lines")} added, {removed} removed"));
            }

            if (HasTimes)
            {
                parts.Add(Times);
            }

            return string.Join(", ", parts);
        }
    }
}
