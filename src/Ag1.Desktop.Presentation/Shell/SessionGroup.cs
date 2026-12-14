using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The sessions of one workspace in the sidebar (plan revision 88, C33; v11), a group of a grouped list. It is kept, and its rows
/// are kept, for as long as the workspace has a session in the list: <see cref="SessionGroups"/> changes it in place.
/// </summary>
public sealed class SessionGroup : ObservableCollection<SessionRow>
{
    public SessionGroup(string key, string name)
    {
        Key = key;
        Name = name;
    }

    /// <summary>The workspace's id.</summary>
    public string Key { get; }

    /// <summary>The workspace's name, as the group's heading; it changes only when the Host first names the workspace.</summary>
    public string Name
    {
        get;
        internal set
        {
            if (!string.Equals(field, value, StringComparison.Ordinal))
            {
                field = value;
                OnPropertyChanged(new PropertyChangedEventArgs(nameof(Name)));
                OnPropertyChanged(new PropertyChangedEventArgs(nameof(AccessibleName)));
            }
        }
    }

    /// <summary>How many sessions it holds.</summary>
    public string CountText => Count.ToString(CultureInfo.CurrentCulture);

    /// <summary>What a screen reader says for the group's heading.</summary>
    public string AccessibleName => string.Create(CultureInfo.CurrentCulture, $"{(Key is SessionGroups.PinnedKey or SessionGroups.ArchivedKey ? string.Empty : "Workspace ")}{Name}, {Count} {(Count == 1 ? "session" : "sessions")}");

    /// <inheritdoc />
    public override string ToString() => AccessibleName;

    /// <inheritdoc />
    protected override void OnCollectionChanged(System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        base.OnCollectionChanged(e);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(CountText)));
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(AccessibleName)));
    }
}
