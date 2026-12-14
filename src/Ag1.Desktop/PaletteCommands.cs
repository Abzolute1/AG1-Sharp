using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Views;

namespace Ag1.Desktop;

/// <summary>
/// The window's commands as the palette lists them (v11, stage C): only those that can run now, each with its keys where it has a
/// shortcut, and what each does. A command runs after the palette has closed and given the keyboard back.
/// </summary>
internal static class PaletteCommands
{
    /// <summary>The commands that can run in <paramref name="context"/> now.</summary>
    public static IReadOnlyList<PaletteEntry> For(ShellContext context, string modelLabel, string accessLabel)
    {
        ArgumentNullException.ThrowIfNull(context);
        ShellViewModel shell = context.Shell;
        SessionItem? session = shell.SelectedSession;
        bool connected = shell.State == ConnectionState.Connected;
        bool showing = session is not null && !context.Nav.ShowingPage;
        var commands = new List<PaletteEntry>();
        void Add(bool when, string id, string title, string detail = "", string shortcut = "", string keywords = "")
        {
            if (when)
            {
                commands.Add(new PaletteEntry(id, title, detail, shortcut.Length > 0 ? Shortcuts.Of(shortcut).Keys : string.Empty, keywords));
            }
        }

        Add(connected, "new-session", "New session", shortcut: Shortcuts.NewSession, keywords: "start create");
        Add(showing && session is { IsClosed: false }, "model", "Switch model…", modelLabel, keywords: "model provider effort");
        Add(showing && session is { IsClosed: false }, "access", "Switch access level…", accessLabel, keywords: "mode permission plan read only");
        Add(shell.Conversation is { IsRunning: true }, "stop", "Stop the running turn", keywords: "cancel halt");
        Add(LastAnswer(shell) is not null, "copy-answer", "Copy the last answer", keywords: "clipboard reply");
        Add(session is not null, "copy-id", "Copy the session ID", session?.Name ?? string.Empty, keywords: "clipboard");
        Add(session is { WorkspacePath.Length: > 0 }, "open-folder", "Open the folder", session?.WorkspaceName ?? string.Empty, keywords: "explorer files");
        Add(session is not null, "record", "Open the session record", keywords: "history events journal");
        Add(connected && session is { IsClosed: false }, "close-session", "Close session…", session?.Name ?? string.Empty, keywords: "end finish");
        Add(true, "sidebar", "Show or hide the sidebar", shortcut: Shortcuts.Sidebar, keywords: "toggle");
        Add(showing, "panel", "Show or hide the session panel", shortcut: Shortcuts.Panel, keywords: "toggle details right");
        Add(true, "settings", "Settings", shortcut: Shortcuts.Settings, keywords: "preferences options");
        Add(true, "workspaces", "Workspaces", keywords: "folders grant");
        Add(connected, "models", "Models", keywords: "provider profile");
        Add(connected, "api-keys", "API keys", keywords: "secret token vault");
        Add(true, "keyboard", "Keyboard shortcuts", "Settings", keywords: "keys hotkeys");
        foreach (ThemeChoice theme in Enum.GetValues<ThemeChoice>())
        {
            Add(context.Preferences.Theme != theme, "theme." + theme.ToString(), "Theme: " + ThemeName(theme), keywords: "theme appearance colour color dark light");
        }

        Add(shell.State is not ConnectionState.Connected and not ConnectionState.Connecting, "reconnect", "Reconnect to the background service", keywords: "connect retry");
        return commands;
    }

    /// <summary>Runs the command <paramref name="entry"/> names; a session's entry opens that session.</summary>
    public static void Run(PaletteEntry entry, ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(context);
        ShellViewModel shell = context.Shell;
        if (entry.SessionId is { } id)
        {
            if (shell.Sessions.FirstOrDefault(session => string.Equals(session.SessionId, id, StringComparison.Ordinal)) is { } chosen)
            {
                context.Nav.Open(chosen);
                context.Commands.FocusComposer();
            }

            return;
        }

        IShellCommands commands = context.Commands;
        SessionItem? selected = shell.SelectedSession;
        Action? run = entry.Id switch
        {
            "new-session" => () => Faults.Run(() => commands.NewSessionAsync(commands.Anchor)),
            "model" => commands.OpenModelMenu,
            "access" => commands.OpenAccessMenu,
            "stop" => () => Faults.Run(() => shell.Conversation?.StopAsync() ?? Task.CompletedTask),
            "copy-answer" => () => _ = LastAnswer(shell) is { } answer && Faults.Copy(answer),
            "copy-id" when selected is not null => () => _ = Faults.Copy(selected.SessionId),
            "open-folder" when selected is not null => () => Faults.Run(() => SessionActions.OpenFolderAsync(selected.WorkspacePath)),
            "record" when selected is not null => () => Record(context, selected),
            "close-session" when selected is not null => () => commands.ConfirmClose(selected),
            "sidebar" => commands.ToggleSidebar,
            "panel" => () => commands.TogglePanel(animate: false),
            "settings" => () => context.Nav.Show("settings"),
            "workspaces" => () => context.Nav.Show("workspaces"),
            "models" => () => context.Nav.Show("models"),
            "api-keys" => () => context.Nav.Show("models"),
            "keyboard" => commands.ShowKeyboardShortcuts,
            "reconnect" => () => Faults.Run(() => shell.ConnectAsync(startHost: true, CancellationToken.None)),
            _ => ThemeOf(entry.Id) is { } theme ? () => commands.ChooseTheme(theme) : null,
        };
        run?.Invoke();
    }

    /// <summary>Opens <paramref name="session"/>'s record.</summary>
    private static void Record(ShellContext context, SessionItem session)
    {
        context.Nav.Open(session);
        context.Commands.OpenRecord("task");
    }

    /// <summary>The theme a <c>theme.</c> command chooses; null for any other id.</summary>
    private static ThemeChoice? ThemeOf(string id)
    {
        foreach (ThemeChoice theme in Enum.GetValues<ThemeChoice>())
        {
            if (string.Equals("theme." + theme.ToString(), id, StringComparison.Ordinal))
            {
                return theme;
            }
        }

        return null;
    }

    /// <summary>The text of the selected session's last answer; null when it has none.</summary>
    private static string? LastAnswer(ShellViewModel shell) =>
        shell.Conversation?.Turns.LastOrDefault(static turn => turn.HasCopy)?.CopyText;

    private static string ThemeName(ThemeChoice theme) => theme switch
    {
        ThemeChoice.System => "Follow Windows",
        _ => theme.ToString(),
    };
}
