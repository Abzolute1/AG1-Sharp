using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;

namespace Ag1.Desktop.Views;

/// <summary>
/// What every view of the window shares (v11): the shell's view model, where the window is, the display preferences, the
/// session overview, and the window's commands. The window makes one and hands it to each view through its
/// <c>Attach</c>, before the view is first drawn; a view binds to it with <c>x:Bind Context.…</c> and keeps no state of the
/// window's own.
/// </summary>
/// <param name="Shell">The shell's view model: everything the Host reports.</param>
/// <param name="Nav">Where the window is, and where it was.</param>
/// <param name="Preferences">The user's display preferences.</param>
/// <param name="Overview">What the session panel says of the selected session.</param>
/// <param name="Commands">What a view may ask of the window.</param>
internal sealed record ShellContext(ShellViewModel Shell, Navigation Nav, DisplayPreferences Preferences, SessionOverview Overview, IShellCommands Commands)
{
    /// <summary>The start (2026-12-12), which New session leads to when there is a model to chat with; null in a window without one.</summary>
    public ChatStartPresenter? Start { get; init; }

    /// <summary>One display choice for the title menu and Appearance. Applies to earlier and future answers.</summary>
    public void ShowThinking(bool show)
    {
        bool hide = !show;
        if (Shell.Thoughts.Hidden == hide)
        {
            return;
        }

        Preferences.ThinkingHidden = hide;
        Shell.Thoughts.Hidden = hide;
        Shell.Conversation?.Transcript.RefreshThinking();
    }
}
