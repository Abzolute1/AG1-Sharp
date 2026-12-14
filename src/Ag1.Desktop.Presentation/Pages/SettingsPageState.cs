namespace Ag1.Desktop.Presentation.Pages;

/// <summary>Where a Host-backed page of Settings is.</summary>
public enum SettingsPageState
{
    /// <summary>Read for the first time.</summary>
    Loading,

    /// <summary>Showing what the Host holds.</summary>
    Ready,

    /// <summary>The Host holds nothing for it yet.</summary>
    Empty,

    /// <summary>It could not be read; the problem says why.</summary>
    Failed,
}
