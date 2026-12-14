using Ag1.Desktop.Presentation.Design;
using Microsoft.UI.Xaml;

namespace Ag1.Desktop.Views;

/// <summary>What a view may ask of the window (v11): the actions that span more than one view.</summary>
internal interface IShellCommands
{
    /// <summary>The window's handle, for a picker or Windows Hello.</summary>
    nint Handle { get; }

    /// <summary>Where a menu the keyboard or the palette asked for opens: the top bar's title.</summary>
    FrameworkElement Anchor { get; }

    /// <summary>Starts a new session: at once in the only workspace, or from a menu of them shown at <paramref name="anchor"/>.</summary>
    Task NewSessionAsync(FrameworkElement anchor);

    /// <summary>Opens the session record on <paramref name="view"/>.</summary>
    void OpenRecord(string view);

    /// <summary>Opens or closes the session panel; a keyboard action is never animated.</summary>
    void TogglePanel(bool animate);

    /// <summary>Shows or hides the sidebar.</summary>
    void ToggleSidebar();

    /// <summary>Closes what lies over the conversation in a narrow window: the session panel, then the sidebar.</summary>
    void CloseOverlays();

    /// <summary>Applies and keeps a theme.</summary>
    void ChooseTheme(ThemeChoice choice);

    /// <summary>Puts the keyboard focus in the composer.</summary>
    void FocusComposer();

    /// <summary>Puts the keyboard focus in the preview's page, such as a board the owner just opened, so that its keys work at once.</summary>
    void FocusPreview();

    /// <summary>Shows the preview of the session on screen again, as it was, or hides it when it shows (row D-P8-117).</summary>
    void TogglePreview();

    /// <summary>Opens the command palette (v11, stage C), or closes it when it is open.</summary>
    void OpenPalette();

    /// <summary>Opens the composer's model menu, when a session is shown.</summary>
    void OpenModelMenu();

    /// <summary>Opens the composer's access menu, when a session is shown.</summary>
    void OpenAccessMenu();

    /// <summary>Shows Settings at its list of keyboard shortcuts.</summary>
    void ShowKeyboardShortcuts();

    /// <summary>Asks before closing <paramref name="session"/>, at the top bar's title.</summary>
    void ConfirmClose(Presentation.Shell.SessionItem session);

    /// <summary>Opens the latest change to <paramref name="path"/> in its row of the transcript and brings it into view.</summary>
    void RevealChange(string path);
}
