using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The files a turn changed (C26), from its receipts as the Host read them, each as v11's inline diff block, and what the card
/// says of files beyond those listed and of commands whose changes are not tracked. Files are kept in place by their path.
/// </summary>
public sealed partial class ChangesBlock : TranscriptBlock
{
    internal ChangesBlock(string turnId)
        : base(turnId, "changes")
    {
    }

    /// <summary>The files, in the order of their first change.</summary>
    public ObservableCollection<FileChange> Files { get; } = [];

    /// <summary>Its one line, for example "Changed 2 files · +5 −0": the block's accessible name.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    /// <summary>What it says of files beyond those listed; empty when every one is.</summary>
    [ObservableProperty]
    public partial string MoreNote { get; private set; } = string.Empty;

    /// <summary>What it says of commands whose changes are not tracked; empty when none ran.</summary>
    [ObservableProperty]
    public partial string CommandsNote { get; private set; } = string.Empty;

    /// <summary>The automation id of the block.</summary>
    public string AutomationId => $"conversation.changes.{TurnId}";

    internal void Show(TurnItem turn, IReadOnlyList<ToolCallItem> calls)
    {
        Summary = turn.CardSummary;
        MoreNote = turn.MoreNote;
        CommandsNote = turn.CommandsNote;
        IReadOnlyList<ChangeRow> rows = turn.ChangeRows;
        for (int index = 0; index < rows.Count; index++)
        {
            ChangeRow row = rows[index];
            int at = IndexOf(row.Path, index);
            FileChange file;
            if (at < 0)
            {
                file = new FileChange(row.Path);
                Files.Insert(index, file);
            }
            else
            {
                file = Files[at];
                if (at != index)
                {
                    Files.Move(at, index);
                }
            }

            file.Show(row, EditDiff.Of(row, calls));
        }

        while (Files.Count > rows.Count)
        {
            Files.RemoveAt(Files.Count - 1);
        }
    }

    private int IndexOf(string path, int from)
    {
        for (int index = from; index < Files.Count; index++)
        {
            if (string.Equals(Files[index].Path, path, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }
}
