namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One setting "Search settings" finds: its page, its name as its row shows it, and other words a person might type for it. The row with
/// this name is the one the page brings into view when the setting is chosen from the search.
/// </summary>
/// <param name="Page">The page name of the page that holds it.</param>
/// <param name="Name">Its row's name.</param>
/// <param name="Words">Other words for it, such as "zoom" for the interface size.</param>
public sealed record SettingsEntry(string Page, string Name, string Words = "")
{
    /// <summary>A key for automation ids: the name in lower case, its spaces as dashes.</summary>
    public string Key => string.Join('-', Name.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Replace(",", string.Empty, StringComparison.Ordinal);
}
