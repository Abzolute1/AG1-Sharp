namespace Ag1.Desktop.Presentation.Pages;

/// <summary>What "Search settings" found on one page: the page, and the settings on it that match (none when only its name does).</summary>
/// <param name="Page">The page.</param>
/// <param name="Settings">Its settings that match, in the page's order.</param>
public sealed record SettingsHit(SettingsSection Page, IReadOnlyList<SettingsEntry> Settings);
