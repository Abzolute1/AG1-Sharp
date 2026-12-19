using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One provider's row in the Models section (v11, stage D; Settings-v11): a neutral monogram, its name, and either the models it gives
/// or "Add key", which opens the key's field in place. A provider whose adapter is planned is coming, never broken. Its key is never
/// held here: the row knows only whether one is kept.
/// </summary>
public sealed partial class ProviderRow : ObservableObject
{
    public ProviderRow(ProviderInfo info)
    {
        Info = info;
    }

    /// <summary>What the Host states of it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(ModelsLine), nameof(Line), nameof(CanAdd), nameof(CanReplace), nameof(IsConnected), nameof(AccessibleName), nameof(HasModels), nameof(IsComing), nameof(CanRemove), nameof(CanCheck), nameof(Description))]
    public partial ProviderInfo Info { get; set; }

    /// <summary>Whether its key's field is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdd), nameof(CanReplace))]
    public partial bool IsOpen { get; set; }

    /// <summary>Whether "Replace key" is offered: a key kept, its field closed, an owner's window.</summary>
    public bool CanReplace => CanChange && Info.Connected && !IsOpen && !Info.NeedsAddress;

    /// <summary>Whether an operation is on its way.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>What became of the last operation, in the Host's or the provider's words; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string Note { get; set; } = string.Empty;

    /// <summary>Whether this window may add or remove its key: an owner's.</summary>
    public bool CanChange { get; init; } = true;

    /// <summary>What its key's field says under it: how a key is checked or confirmed before it is kept.</summary>
    public string Hint { get; set; } = string.Empty;

    /// <summary>Its id.</summary>
    public string Id => Info.Id;

    /// <summary>Its name.</summary>
    public string Name => Info.Name;

    /// <summary>The letter on its tile: neutral, never a brand.</summary>
    public string Monogram => Info.Name.Length > 0 ? char.ToUpperInvariant(Info.Name[0]).ToString() : "?";

    /// <summary>The models it gives, in one muted line; empty when it gives none yet.</summary>
    public string ModelsLine => string.Join(", ", Info.Models);

    /// <summary>
    /// The muted line under its name: its models, and when its key was last checked; what its support means when it is not ready; or
    /// that it is coming.
    /// </summary>
    public string Line => Info switch
    {
        { Support: ProviderSupport.Planned } => Info.SupportNote ?? "Coming",
        { Connected: true } => ModelsLine + (Info.Checked is { } checkedAt ? " · checked " + checkedAt.ToLocalTime().ToString("d MMM", System.Globalization.CultureInfo.CurrentCulture) : string.Empty),
        _ => Info.SupportNote ?? ModelsLine,
    };

    /// <summary>
    /// The quiet line under its name where it has no key (Settings-v11): what its support means when it is not ready, else the models it
    /// gives in a few words ("GPT and o-series models").
    /// </summary>
    public string Description => Info switch
    {
        { Support: ProviderSupport.Planned } => Info.SupportNote ?? "Coming in a later version",
        { SupportNote: { } note } when note.StartsWith("Never live-verified", StringComparison.Ordinal) =>
            ProviderFacts.LineOf(Info.Id) + " · Not tested live",
        { SupportNote: { } note } => note,
        _ => ProviderFacts.LineOf(Info.Id) is { Length: > 0 } line ? line : ModelsLine,
    };

    /// <summary>The page of its own site where a key is made; null when not known.</summary>
    public Uri? KeyPage => ProviderFacts.KeyPageOf(Info.Id);

    /// <summary>The address of its mark, when one is supplied; null shows its letter, in the same place and size.</summary>
    public string? Mark { get; init; }

    /// <summary>Whether it gives any model.</summary>
    public bool HasModels => Info.Models.Count > 0 && Info.Connected;

    /// <summary>Whether a key is kept for it.</summary>
    public bool IsConnected => Info.Connected && Info.Problem is null;

    /// <summary>Whether Remove is offered: a key kept, in an owner's window.</summary>
    public bool CanRemove => CanChange && Info.Connected;

    /// <summary>Whether the Host can check a kept key again (<c>provider.check</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCheck))]
    public partial bool Checks { get; set; }

    /// <summary>Whether "Check" is offered: a key kept, a Host that checks, an owner's window.</summary>
    public bool CanCheck => Checks && CanRemove;

    /// <summary>Whether its adapter is planned: shown as coming.</summary>
    public bool IsComing => Info.Support == ProviderSupport.Planned;

    /// <summary>Whether "Add key" is offered: a provider the Host supports, without a key, its field closed.</summary>
    public bool CanAdd => CanChange && !IsComing && !Info.NeedsAddress && !Info.Connected && !IsOpen;

    /// <summary>Whether a note is shown.</summary>
    public bool HasNote => Note.Length > 0;

    /// <summary>Its state in a word or two at the row's right; empty when "Add key" stands there.</summary>
    public string State => Info switch
    {
        { Support: ProviderSupport.Planned } => "Coming",
        { NeedsAddress: true, Connected: false } => "Set up with ag1s provider add",
        { Problem: not null } => "Key not accepted",
        { Connected: true, Support: ProviderSupport.Limited } => "Connected, limited",
        { Connected: true } => "Connected",
        _ => string.Empty,
    };

    /// <summary>The automation id of its row; its controls add <c>.add</c>, <c>.save</c>, <c>.remove</c>, <c>.check</c>.</summary>
    public string AutomationId => "models.provider." + Info.Id;

    /// <summary>What a screen reader says for it.</summary>
    public string AccessibleName => string.Join(", ", new[] { Info.Name, State.Length > 0 ? State : "no key", HasModels ? ModelsLine : string.Empty, Info.Problem ?? string.Empty }.Where(static part => part.Length > 0));
}
