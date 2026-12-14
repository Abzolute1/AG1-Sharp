namespace Ag1.Desktop.Presentation.Pages;

/// <summary>How far the Host supports a provider (v11, stage D).</summary>
public enum ProviderSupport
{
    /// <summary>Its adapter is built: a key can be added and its models used.</summary>
    Ready = 0,

    /// <summary>Built, with features missing; the row says so in a muted word.</summary>
    Limited,

    /// <summary>Not built yet: the row shows it as coming, and offers nothing.</summary>
    Planned,
}
