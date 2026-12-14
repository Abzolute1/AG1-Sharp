using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// One tab of the preview's strip (2026-12-13): a page the chat showed in the pane, or the chat's board of mockups, named by its title as
/// plain text, with its path for the tooltip, and marked while the pane shows it.
/// </summary>
public sealed partial class PreviewTab : ObservableObject
{
    internal PreviewTab(string key)
    {
        Key = key;
        Title = PreviewTabOpens.NameOf(key);
    }

    /// <summary>What the tab shows: a file's path in the folder, a folder's board with its slash, or <see cref="PreviewTabOpens.MockupsKey"/>.</summary>
    public string Key { get; }

    /// <summary>Whether it is the chat's own board of mockups.</summary>
    public bool IsMockups => string.Equals(Key, PreviewTabOpens.MockupsKey, StringComparison.Ordinal);

    /// <summary>What the tooltip says: the file's path, or what the board is.</summary>
    public string Path => IsMockups ? "This chat's mockups" : Key;

    /// <summary>The page's title, plain and on one line; its file's name until the page said one.</summary>
    [ObservableProperty]
    public partial string Title { get; internal set; }

    /// <summary>How many mockups the board holds, for the board's tab; 0 when it is not known or the tab is a page's.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(AccessibleName))]
    public partial int Count { get; internal set; }

    /// <summary>The count as the tab draws it after its title; empty without one.</summary>
    public string CountText => Count > 0 ? Count.ToString(CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>Whether the pane shows it now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsCurrent { get; internal set; }

    /// <summary>The tab's automation id: <c>preview.tab.</c> and its key, the board's <c>preview.tab.mockups</c>.</summary>
    public string AutomationId => "preview.tab." + (IsMockups ? "mockups" : Key);

    /// <summary>What a screen reader says of it.</summary>
    public string AccessibleName => (Count > 0 ? $"{Title}, {CountText}" : Title) + (IsCurrent ? ", shown" : string.Empty);

    partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(AccessibleName));
}
