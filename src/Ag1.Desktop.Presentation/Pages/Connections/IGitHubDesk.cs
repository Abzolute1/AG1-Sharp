namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// What Settings → GitHub asks of the desktop around it, on the UI thread: the clipboard, for the one-time code, and the default browser,
/// for GitHub's pages. The window gives the real ones; a test gives one that records.
/// </summary>
public interface IGitHubDesk
{
    /// <summary>Puts <paramref name="text"/> on the clipboard; false when Windows refused it.</summary>
    bool Copy(string text);

    /// <summary>Opens <paramref name="page"/> in the default browser.</summary>
    void Open(Uri page);
}
