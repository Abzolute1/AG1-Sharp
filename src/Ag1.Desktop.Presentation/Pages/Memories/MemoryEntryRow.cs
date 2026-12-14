using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>One entry of Settings → Memories, as the Host listed it: its words, when it last changed, and who wrote it.</summary>
/// <param name="Id">The entry, <c>mem_...</c>.</param>
/// <param name="Text">What it says.</param>
/// <param name="IsActive">Whether it is on, given to the model; an entry that is off (archived) is not, until it is turned on again.</param>
/// <param name="Line">The quiet line under it: when it changed, by whom, and whether it is off.</param>
/// <param name="WorkspaceId">The folder's workspace, for a folder's entry; null for an entry about the owner.</param>
public sealed record MemoryEntryRow(string Id, string Text, bool IsActive, string Line, WorkspaceId? WorkspaceId = null)
{
    /// <summary>The row's AutomationId, and the stem of its buttons'.</summary>
    public string AutomationId => "memories.row." + Id;

    /// <summary>The row of <paramref name="entry"/>.</summary>
    public static MemoryEntryRow Of(MemoryEntryBody entry, WorkspaceId? workspace = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string by = entry.By switch
        {
            "owner" => "by you",
            // Only a write about the owner asks them first; what a model keeps about a folder is written without asking.
            "model" when workspace is null => "by a model, with your approval",
            _ => "by a model",
        };
        string line = "Changed " + When(entry.UpdatedUtc) + ", " + by + (entry.Active ? string.Empty : ". Off: not given to the model");
        return new MemoryEntryRow(entry.Id, entry.Text, entry.Active, line, workspace);
    }

    /// <summary>The day an entry changed, in this PC's time, as "12 Dec 2026"; the stamp as it is when it is not a time.</summary>
    public static string When(string stamp) =>
        DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset at)
            ? at.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)
            : stamp;
}
