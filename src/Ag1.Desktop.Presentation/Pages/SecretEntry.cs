using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One secret the Host knows of, as the Secrets page shows it (plan revision 90, C35): whether a value is set and its
/// fingerprint, never the value.
/// </summary>
public sealed partial class SecretEntry : ObservableObject
{
    public SecretEntry(string kind, string name, string label)
    {
        Kind = kind;
        Name = name;
        Label = label;
    }

    /// <summary>The secret's kind, for example <c>provider</c>.</summary>
    public string Kind { get; }

    /// <summary>Its name within the kind; for a provider's key, the profile's id.</summary>
    public string Name { get; }

    /// <summary>What the page calls it.</summary>
    public string Label { get; }

    /// <summary>Whether the Host holds a value.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial bool Present { get; private set; }

    /// <summary>The value's fingerprint, when one is set.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial string? Fingerprint { get; private set; }

    /// <summary>Whether a change is on its way to the Host.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>What happened to the last change, or why it failed; empty before any.</summary>
    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    /// <summary>"Set · a1b2c3d4" or "Not set".</summary>
    public string StateText => Present ? $"Set · {Fingerprint}" : "Not set";

    /// <summary>The automation id stem of the entry's controls, for example <c>secrets.provider.anthropic</c>.</summary>
    public string AutomationStem => $"secrets.{Kind}.{Name}";

    /// <summary>Shows what the Host answered.</summary>
    public void Show(SecretStatusBody status)
    {
        ArgumentNullException.ThrowIfNull(status);
        Present = status.Present;
        Fingerprint = status.Present ? status.Fingerprint8 : null;
    }
}
