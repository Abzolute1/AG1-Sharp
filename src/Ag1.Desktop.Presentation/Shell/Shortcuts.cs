namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The window's keyboard shortcuts (v11, stage C): one coherent set, each said where it helps, and the rule of when one may fire.
/// A shortcut never takes a key a text field would use itself: while text is being composed with an input method nothing fires,
/// and the keys that move the caret in a field with text (Ctrl+Up and Ctrl+Down) go to the field.
/// </summary>
public static class Shortcuts
{
    public const string NewSession = "new-session";
    public const string Palette = "palette";
    public const string Sidebar = "sidebar";
    public const string Panel = "panel";
    public const string PanelAlias = "panel-alias";
    public const string Settings = "settings";
    public const string FocusComposer = "focus-composer";
    public const string Back = "back";
    public const string Forward = "forward";
    public const string PreviousSession = "previous-session";
    public const string NextSession = "next-session";
    public const string Regions = "regions";
    public const string Close = "close";
    public const string PreviewWide = "preview-wide";
    public const string Preview = "preview";

    /// <summary>Every shortcut, in the order Settings lists them.</summary>
    public static IReadOnlyList<Shortcut> All { get; } =
    [
        new(Palette, "Search sessions and commands", "K", Control: true),
        new(NewSession, "New session", "N", Control: true),
        new(FocusComposer, "Go to the message box", "L", Control: true),
        new(PreviousSession, "Previous session", "Up", Control: true),
        new(NextSession, "Next session", "Down", Control: true),
        new(Back, "Back", "Left", Alt: true),
        new(Forward, "Forward", "Right", Alt: true),
        new(Sidebar, "Show or hide the sidebar", "B", Control: true),
        new(Panel, "Show or hide the session panel", "J", Control: true),
        new(Preview, "Show or hide the preview", "P", Control: true, Shift: true),
        new(PreviewWide,"Give the preview the whole window, or the chat back", "E", Control: true, Shift: true),
        new(Settings, "Settings", "Comma", Control: true),
        new(Regions, "Move between the sidebar and the session", "F6"),
        new(Close, "Close a menu, the palette or an overlay", "Escape"),
        new(PanelAlias, "Show or hide the session panel", "D", Control: true),
    ];

    /// <summary>The shortcuts Settings lists: every one but an alias kept for the hand that learned it.</summary>
    public static IReadOnlyList<Shortcut> Listed { get; } = [.. All.Where(static shortcut => !string.Equals(shortcut.Id, PanelAlias, StringComparison.Ordinal))];

    /// <summary>The shortcut of <paramref name="id"/>.</summary>
    /// <exception cref="KeyNotFoundException">No shortcut has that id.</exception>
    public static Shortcut Of(string id) => All.FirstOrDefault(shortcut => string.Equals(shortcut.Id, id, StringComparison.Ordinal))
        ?? throw new KeyNotFoundException("No shortcut is called " + id + ".");

    /// <summary>
    /// Whether the shortcut of <paramref name="id"/> may act where the keyboard is now (<paramref name="focus"/>); when it may
    /// not, the key goes on to the focused control as if no shortcut had it.
    /// </summary>
    public static bool Fires(string id, FocusFacts focus)
    {
        ArgumentNullException.ThrowIfNull(focus);
        if (focus.Composing)
        {
            // An input method's composition owns every key until it ends.
            return false;
        }

        return id switch
        {
            // Ctrl+Up and Ctrl+Down move the caret by paragraph in a field with text; in an empty field, or none, they move between sessions.
            PreviousSession or NextSession => !focus.InTextField || !focus.HasText,
            _ => true,
        };
    }
}
