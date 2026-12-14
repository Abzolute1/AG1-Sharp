using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One model on Settings → Models (2026-12-03): its name, its provider, one muted line, and whether the model menu shows it, as the
/// Host holds it (<c>model.show</c>).
/// </summary>
public sealed partial class ModelMenuRow : ObservableObject
{
    public ModelMenuRow(string id, string name, string providerId, string provider, string line, bool inUse, bool shown)
    {
        Id = id;
        Name = name;
        ProviderId = providerId;
        Provider = provider;
        Line = line;
        InUse = inUse;
        Shown = shown;
    }

    /// <summary>The profile's id, which <c>model.show</c> names.</summary>
    public string Id { get; }

    /// <summary>The model's name.</summary>
    public string Name { get; }

    /// <summary>The provider's id, such as <c>anthropic</c>; the profile's own place for a model with no provider of the catalog.</summary>
    public string ProviderId { get; }

    /// <summary>The provider in words, the group the model is listed under.</summary>
    public string Provider { get; }

    /// <summary>Where it runs, how much it can think, and whether new sessions use it.</summary>
    public string Line { get; }

    /// <summary>Whether new sessions use it: the menu shows it whatever its switch says.</summary>
    public bool InUse { get; }

    /// <summary>Whether the model menu shows it.</summary>
    [ObservableProperty]
    public partial bool Shown { get; set; }

    /// <summary>The automation id of its switch.</summary>
    public string AutomationId => "models.menu." + Id;

    /// <summary>Whether every word of <paramref name="words"/> is in its name, provider or line.</summary>
    public bool Matches(IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        string text = Name + " " + Provider + " " + Id + " " + Line;
        return words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
