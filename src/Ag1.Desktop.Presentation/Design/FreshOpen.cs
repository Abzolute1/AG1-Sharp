namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// How the window opens (the owner's of 2026-12-12, "so when AG1 is opened fresh it shows the chat window with the greet"): both side
/// panels closed, the sessions at the left and the session panel at the right, so that the start is all there is. What the owner opens
/// stays open for that run; the panels' widths and every other choice are kept as they were.
/// </summary>
public static class FreshOpen
{
    /// <summary>Closes both side panels in <paramref name="preferences"/> before the window reads them.</summary>
    public static void Apply(DisplayPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        preferences.SidebarOpen = false;
        preferences.PanelOpen = false;
    }
}
