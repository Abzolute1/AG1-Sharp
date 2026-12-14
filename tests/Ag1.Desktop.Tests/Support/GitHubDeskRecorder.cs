using Ag1.Desktop.Presentation.Pages;

namespace Ag1.Desktop.Tests.Support;

/// <summary>Settings → GitHub's clipboard and browser for a test: what was copied and opened is kept; the clipboard can refuse.</summary>
internal sealed class GitHubDeskRecorder : IGitHubDesk
{
    /// <summary>Whether the clipboard takes what is copied.</summary>
    public bool Takes { get; set; } = true;

    /// <summary>What was put on the clipboard, in order.</summary>
    public List<string> Copied { get; } = [];

    /// <summary>The pages opened, in order.</summary>
    public List<Uri> Opened { get; } = [];

    public bool Copy(string text)
    {
        if (Takes)
        {
            Copied.Add(text);
        }

        return Takes;
    }

    public void Open(Uri page) => Opened.Add(page);
}
