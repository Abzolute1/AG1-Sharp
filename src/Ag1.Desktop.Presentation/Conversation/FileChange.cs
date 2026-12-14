using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// One file a turn changed (C26; v11: the inline diff block): its path, its lines added and removed, which are the only colour
/// the transcript has, and the lines the model's calls show, the first few until the reader asks for the rest.
/// </summary>
public sealed partial class FileChange : ObservableObject
{
    /// <summary>How many lines show before the reader asks for more.</summary>
    public const int FirstLines = 8;

    internal FileChange(string path)
    {
        Path = path;
    }

    /// <summary>The file, relative to the workspace root.</summary>
    public string Path { get; }

    /// <summary>What the turn did to it when that is not a plain edit, for example "New file"; empty for an edit.</summary>
    [ObservableProperty]
    public partial string KindNote { get; private set; } = string.Empty;

    /// <summary>Lines added, for example <c>+14</c>; empty when unknown.</summary>
    [ObservableProperty]
    public partial string Added { get; private set; } = string.Empty;

    /// <summary>Lines removed, for example <c>−5</c>; empty when unknown.</summary>
    [ObservableProperty]
    public partial string Removed { get; private set; } = string.Empty;

    /// <summary>The lines shown now.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DiffLine> Shown { get; private set; } = [];

    /// <summary>What the button under the lines says, for example "Show 13 more lines"; empty when every line shows.</summary>
    [ObservableProperty]
    public partial string More { get; private set; } = string.Empty;

    /// <summary>What a screen reader says for the block.</summary>
    [ObservableProperty]
    public partial string AutomationName { get; private set; } = string.Empty;

    /// <summary>Whether every line shows.</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; private set; }

    /// <summary>Every line the calls show.</summary>
    public IReadOnlyList<DiffLine> Lines { get; private set; } = [];

    /// <summary>The reader shows the rest of the lines, or the first few again.</summary>
    public void Toggle()
    {
        IsExpanded = !IsExpanded;
        Refresh();
    }

    internal void Show(ChangeRow change, IReadOnlyList<DiffLine> lines)
    {
        KindNote = change.Kind switch
        {
            Ag1.Contracts.Ipc.ChangeKinds.Created => "New file",
            Ag1.Contracts.Ipc.ChangeKinds.Deleted => "Deleted",
            Ag1.Contracts.Ipc.ChangeKinds.Unchanged => "Back as it was",
            Ag1.Contracts.Ipc.ChangeKinds.Uncertain => "May have changed",
            _ => change.Changes > 1 ? change.Times : string.Empty,
        };
        Added = change.Added is { } added ? "+" + added.ToString(CultureInfo.CurrentCulture) : string.Empty;
        Removed = change.Removed is { } removed ? "−" + removed.ToString(CultureInfo.CurrentCulture) : string.Empty;
        AutomationName = change.AccessibleName;
        if (!Lines.SequenceEqual(lines))
        {
            Lines = lines;
            Refresh();
        }
    }

    private void Refresh()
    {
        bool all = IsExpanded || Lines.Count <= FirstLines + 2;
        Shown = all ? Lines : [.. Lines.Take(FirstLines)];
        More = Lines.Count <= FirstLines + 2
            ? string.Empty
            : IsExpanded ? "Show fewer lines" : string.Create(CultureInfo.CurrentCulture, $"Show {Lines.Count - FirstLines} more lines");
    }
}
