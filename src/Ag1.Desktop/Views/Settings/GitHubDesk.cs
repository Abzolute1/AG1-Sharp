using Ag1.Desktop.Presentation.Pages;

namespace Ag1.Desktop.Views.Settings;

/// <summary>Settings → GitHub's clipboard and browser: Windows', through <see cref="Faults"/>, so that neither can end the app.</summary>
internal sealed class GitHubDesk : IGitHubDesk
{
    public bool Copy(string text) => Faults.Copy(text);

    public void Open(Uri page) => Faults.Run(() => Faults.OpenAsync(page));
}
