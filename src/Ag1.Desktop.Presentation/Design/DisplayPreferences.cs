using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// The user's display preferences: the theme (contract 9), the session panel's width and whether it is open (plan
/// revision 87, C32), whether the sidebar is shown, where the window was (v11, D6), which local models the model menu offers, and how the
/// window looks and reads (<see cref="Design.Appearance"/>, Settings → Appearance, 2026-12-03). They are the desktop's own, since they change how things look and nothing the Host decides (plan
/// revision 70, C3). They are kept in one file per user, <c>desktop\preferences.txt</c> under the data directory, one
/// <c>name=value</c> line each; a file that cannot be read gives the defaults, a value out of range is ignored, and the Host validates each
/// image request independently.
/// </summary>
public sealed partial class DisplayPreferences : ObservableObject
{
    private const string ThemeKey = "theme";
    private const string PanelWidthKey = "panel.width";
    private const string PanelOpenKey = "panel.open";
    private const string OverviewOpenKey = "panel.overview";
    private const string NotificationsKey = "notifications";
    private const string SidebarOpenKey = "sidebar.open";
    private const string WindowKey = "window";
    private const string CaptureHiddenKey = "capture.hidden";
    private const string LocalMenuKey = "localmodels.menu";
    private const string CultureKey = "culture";
    private const string FolderKey = "sessions.folder";
    private const string ProjectsKey = "projects.folder";
    private const string GreetingsKey = "start.greetings";
    private const string ThinkingOpenKey = "thinking.open";
    private const string ThinkingHiddenKey = "thinking.hidden";
    private const string ThinkingWindowKey = "thinking.window";
    private const string TodoOpenKey = "todo.open";
    private const string KeepServerKey = "localserver.keep";
    private readonly string? _file;
    private readonly bool _loaded;
    private Appearance _appearance;
    private bool _reading;

    private DisplayPreferences(string? file, ThemeChoice theme, double panelWidth, bool panelOpen, bool overviewOpen, bool notifications = true, bool sidebarOpen = true, WindowPlace? window = null, bool hideFromCapture = false, IReadOnlyList<string>? localMenu = null, Appearance? appearance = null)
    {
        _appearance = (appearance ?? Appearance.Default).Clamped();
        _file = file;
        Theme = theme;
        PanelWidth = panelWidth;
        PanelOpen = panelOpen;
        OverviewOpen = overviewOpen;
        Notifications = notifications;
        SidebarOpen = sidebarOpen;
        Window = window;
        HideFromCapture = hideFromCapture;
        LocalMenu = localMenu;
        _loaded = true;
    }

    /// <summary>The chosen theme.</summary>
    [ObservableProperty]
    public partial ThemeChoice Theme { get; set; }

    /// <summary>The session panel's width in device-independent pixels, as the user last left it (C32).</summary>
    [ObservableProperty]
    public partial double PanelWidth { get; set; }

    /// <summary>Whether the session panel was open when the user last left it (C32).</summary>
    [ObservableProperty]
    public partial bool PanelOpen { get; set; }

    /// <summary>Whether the overview shows its details under its state line, as the user last left it (C32).</summary>
    [ObservableProperty]
    public partial bool OverviewOpen { get; set; }

    /// <summary>Whether the desktop says what happens outside its window: toasts (C37). On unless the user turned it off.</summary>
    [ObservableProperty]
    public partial bool Notifications { get; set; }

    /// <summary>Whether the sidebar was shown in a wide window when the user last left it (v11). On at first.</summary>
    [ObservableProperty]
    public partial bool SidebarOpen { get; set; }

    /// <summary>Where the window was when it was last closed (D6); null before the first close, or when it was not kept.</summary>
    [ObservableProperty]
    public partial WindowPlace? Window { get; set; }

    /// <summary>
    /// Whether the window is left out of screenshots and screen recordings, the user's own included. Off unless the user
    /// turned it on: contained programs run on a desktop of their own and cannot read the screen either way (audit C5).
    /// </summary>
    [ObservableProperty]
    public partial bool HideFromCapture { get; set; }

    /// <summary>True if Windows rejected capture exclusion for this window on startup.</summary>
    public bool CaptureUnavailable { get; set; }

    /// <summary>Whether the most recent write to the preferences file failed.</summary>
    public bool SaveFailed { get; private set; }

    /// <summary>
    /// The library's models (by their ids) the user chose for the model menu in Models → Local models, before 2026-12-04; null when there
    /// is no such choice. Since D-P8-97 the Host keeps the one model the local server starts with: this older choice is handed to it once
    /// and cleared (<see cref="Pages.LocalStartMigration"/>), so it is no longer written; it is read only for that, and for a Host from
    /// before, which keeps no choice.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<string>? LocalMenu { get; set; }

    /// <summary>How the window looks and reads (Settings → Appearance); a value out of its range is brought into it, then kept.</summary>
    public Appearance Appearance
    {
        get => _appearance;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (SetProperty(ref _appearance, value.Clamped()))
            {
                Save();
            }
        }
    }

    /// <summary>
    /// The language dates, times and numbers are written in, by its culture's name (<see cref="Cultures"/>); empty for Windows' own. Applied
    /// at the next start (Settings → General).
    /// </summary>
    [ObservableProperty]
    public partial string Culture { get; set; } = string.Empty;

    /// <summary>The folder, by its workspace's id, a new session starts in; empty for a new chat with no folder (Settings → General).</summary>
    [ObservableProperty]
    public partial string NewSessionFolder { get; set; } = string.Empty;

    /// <summary>
    /// The folder New project makes projects in, in full (Settings → Folders and tools, plan revision 150); empty for
    /// <c>Documents\AG1 Projects</c>, made the first time a project is.
    /// </summary>
    [ObservableProperty]
    public partial string ProjectsFolder { get; set; } = string.Empty;

    /// <summary>
    /// Whether a new reasoning block in the transcript starts unfolded, as the owner last left one (row D-P8-117). Folded until they first
    /// unfold one.
    /// </summary>
    [ObservableProperty]
    public partial bool ThinkingOpen { get; set; }

    /// <summary>The owner's choices for generating images in ordinary chat.</summary>
    [ObservableProperty]
    public partial ImagePreferences Images { get; set; } = new();

    /// <summary>Optional image engine for this window. No server state or temporary port is saved.</summary>
    public Shell.ImageServerControl? ImageEngine { get; set; }

    /// <summary>The destination at Send. An installed engine overrides only the local port.</summary>
    public ImagePreferences ImagesForSend => ImageEngine?.ForSend(Images) ?? Images;

    /// <summary>Last selected WebUI port on this PC.</summary>
    public int ImagePort
    {
        get => Images.Port;
        set => Images = Images with { Port = value };
    }

    /// <summary>Vary the heading on a new chat with the time of day.</summary>
    [ObservableProperty]
    public partial bool VaryGreetings { get; set; }

    /// <summary>Hide reasoning in every chat, without changing the model's effort or the session record.</summary>
    [ObservableProperty]
    public partial bool ThinkingHidden { get; set; }

    /// <summary>
    /// Whether a reasoning block that arrives shows the window of its newest lines rather than only its newest line, as the owner last
    /// left one (row D-P8-123). The window until they first collapse one.
    /// </summary>
    [ObservableProperty]
    public partial bool ThinkingWindow { get; set; } = true;

    /// <summary>
    /// Whether the live to-do list over the message box shows its items, or only its one line, as the owner last left it (2026-12-10).
    /// Open until they first close it.
    /// </summary>
    [ObservableProperty]
    public partial bool TodoOpen { get; set; } = true;

    /// <summary>
    /// Whether the local model server AG1 started keeps running when AG1 closes (Settings → Models → Local models, the owner's request of
    /// 2026-12-13). Off unless the owner turned it on: the server then stops with AG1 and its GPU memory is freed. The owner's alone: it is
    /// kept here, which the Host never reads, so neither a model's tool nor the automation role can change it.
    /// </summary>
    [ObservableProperty]
    public partial bool KeepServer { get; set; }

    /// <summary>The preferences kept in <paramref name="file"/>, or the defaults when it is missing or unreadable.</summary>
    public static DisplayPreferences Load(string file)
    {
        ThemeChoice theme = ThemeChoice.Graphite;
        double width = PanelSizes.Default;
        bool open = false;
        bool overview = true;
        bool notifications = true;
        bool sidebar = true;
        WindowPlace? window = null;
        bool hidden = false;
        IReadOnlyList<string>? menu = null;
        Appearance appearance = Appearance.Default;
        (string culture, string folder, string projects, bool thinking, bool live, bool todo) = (string.Empty, string.Empty, string.Empty, false, true, true);
        bool keepServer = false;
        bool hideThinking = false;
        bool greetings = false;
        var images = new ImagePreferences();
        try
        {
            foreach ((string key, string value) in ReadPairs(file))
            {
                images = images.Read(key, value);
                greetings |= string.Equals(key, GreetingsKey, StringComparison.Ordinal) && bool.TryParse(value, out bool vary) && vary;
                hideThinking |= string.Equals(key, ThinkingHiddenKey, StringComparison.Ordinal) && bool.TryParse(value, out bool hides) && hides;
                keepServer |= string.Equals(key, KeepServerKey, StringComparison.Ordinal) && bool.TryParse(value, out bool keeps) && keeps;
                if (string.Equals(key, ThemeKey, StringComparison.Ordinal) && Enum.TryParse(value, ignoreCase: false, out ThemeChoice chosen) && Enum.IsDefined(chosen))
                {
                    theme = chosen;
                }
                else if (string.Equals(key, PanelWidthKey, StringComparison.Ordinal) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double kept) && PanelSizes.IsKeepable(kept))
                {
                    width = kept;
                }
                else if (string.Equals(key, PanelOpenKey, StringComparison.Ordinal) && bool.TryParse(value, out bool wasOpen))
                {
                    open = wasOpen;
                }
                else if (string.Equals(key, OverviewOpenKey, StringComparison.Ordinal) && bool.TryParse(value, out bool shown))
                {
                    overview = shown;
                }
                else if (string.Equals(key, NotificationsKey, StringComparison.Ordinal) && bool.TryParse(value, out bool told))
                {
                    notifications = told;
                }
                else if (string.Equals(key, SidebarOpenKey, StringComparison.Ordinal) && bool.TryParse(value, out bool shownSidebar))
                {
                    sidebar = shownSidebar;
                }
                else if (string.Equals(key, WindowKey, StringComparison.Ordinal) && WindowPlace.Parse(value) is { } place)
                {
                    window = place;
                }
                else if (string.Equals(key, CaptureHiddenKey, StringComparison.Ordinal) && bool.TryParse(value, out bool wasHidden))
                {
                    hidden = wasHidden;
                }
                else if (string.Equals(key, LocalMenuKey, StringComparison.Ordinal))
                {
                    menu = value.Split('|', StringSplitOptions.RemoveEmptyEntries);
                }
                else if (General(key, value) is { } general)
                {
                    (culture, folder, projects, thinking, live, todo) = (general.Culture ?? culture, general.Folder ?? folder, general.Projects ?? projects, general.Thinking ?? thinking, general.Window ?? live, general.Todo ?? todo);
                }
                else if (appearance.TryRead(key, value, out Appearance read))
                {
                    appearance = read;
                }
            }
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            // The defaults stand.
        }

        var preferences = new DisplayPreferences(file, theme, width, open, overview, notifications, sidebar, window, hidden, menu, appearance);
        preferences.SetLoaded(culture, folder, projects, thinking, live, todo, keepServer, hideThinking, greetings, images);
        return preferences;
    }

    private static IEnumerable<(string Key, string Value)> ReadPairs(string file)
    {
        foreach (string line in File.ReadLines(file))
        {
            int separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0)
            {
                yield return (line[..separator], line[(separator + 1)..]);
            }
        }
    }

    /// <summary>Preferences kept nowhere, for a test or a window without a data directory.</summary>
    public static DisplayPreferences InMemory(ThemeChoice theme = ThemeChoice.Graphite) => new(file: null, theme, PanelSizes.Default, panelOpen: false, overviewOpen: true);

    /// <summary>The file of the current user's preferences: <c>desktop\preferences.txt</c> in the data directory.</summary>
    public static string FileIn(string dataDirectory) => Path.Combine(dataDirectory, "desktop", "preferences.txt");

    partial void OnThemeChanged(ThemeChoice value) => Save();

    partial void OnPanelWidthChanged(double value) => Save();

    partial void OnPanelOpenChanged(bool value) => Save();

    partial void OnOverviewOpenChanged(bool value) => Save();

    partial void OnNotificationsChanged(bool value) => Save();

    partial void OnSidebarOpenChanged(bool value) => Save();

    partial void OnWindowChanged(WindowPlace? value) => Save();

    partial void OnHideFromCaptureChanged(bool value) => Save();

    partial void OnLocalMenuChanged(IReadOnlyList<string>? value) => Save();

    partial void OnCultureChanged(string value) => Save();

    partial void OnNewSessionFolderChanged(string value) => Save();

    partial void OnProjectsFolderChanged(string value) => Save();

    partial void OnThinkingOpenChanged(bool value) => Save();

    partial void OnImagesChanged(ImagePreferences value) => Save();

    partial void OnVaryGreetingsChanged(bool value) => Save();

    partial void OnThinkingHiddenChanged(bool value) => Save();

    partial void OnThinkingWindowChanged(bool value) => Save();

    partial void OnTodoOpenChanged(bool value) => Save();

    partial void OnKeepServerChanged(bool value) => Save();

    /// <summary>Whether <paramref name="value"/> can be kept as the folder of new projects: a full path on one line, of a sane length.</summary>
    public static bool IsProjectsFolder(string value) =>
        value is { Length: > 0 and <= 400 } && value.IndexOfAny(['\r', '\n']) < 0 && Path.IsPathFullyQualified(value);

    /// <summary>
    /// A line of General's or of Folders': the language of dates and numbers, the folder of new sessions, or that of new projects; or the
    /// transcript's fold of reasoning, or its window while it arrives; or whether the to-do list shows its items; null for another line.
    /// </summary>
    private static (string? Culture, string? Folder, string? Projects, bool? Thinking, bool? Window, bool? Todo)? General(string key, string value) => key switch
    {
        CultureKey => Cultures.Offered(value) ? (value, null, null, null, null, null) : (null, null, null, null, null, null),
        FolderKey => value.Length <= 64 && value.All(static letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-') ? (null, value, null, null, null, null) : (null, null, null, null, null, null),
        ProjectsKey => IsProjectsFolder(value) ? (null, null, value, null, null, null) : (null, null, null, null, null, null),
        ThinkingOpenKey => (null, null, null, bool.TryParse(value, out bool open) ? open : null, null, null),
        ThinkingWindowKey => (null, null, null, null, bool.TryParse(value, out bool window) ? window : null, null),
        TodoOpenKey => (null, null, null, null, null, bool.TryParse(value, out bool todo) ? todo : null),
        _ => null,
    };

    /// <summary>The values read from the file, put in place without writing it again.</summary>
    private void SetLoaded(string culture, string folder, string projects, bool thinking, bool window, bool todo, bool keepServer, bool hideThinking, bool greetings, ImagePreferences images)
    {
        _reading = true;
        ThinkingHidden = hideThinking;
        Images = images;
        VaryGreetings = greetings;
        (Culture, NewSessionFolder, ProjectsFolder, ThinkingOpen, ThinkingWindow, TodoOpen, KeepServer) = (culture, folder, projects, thinking, window, todo, keepServer);
        _reading = false;
    }



    private void Save()
    {
        if (_file is null || !_loaded || _reading)
        {
            return;
        }

        string temporary = _file + "." + Path.GetRandomFileName();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(
                temporary,
                string.Create(CultureInfo.InvariantCulture, $"{ThemeKey}={Theme}\n{PanelWidthKey}={PanelWidth:0.#}\n{PanelOpenKey}={PanelOpen}\n{OverviewOpenKey}={OverviewOpen}\n{NotificationsKey}={Notifications}\n{SidebarOpenKey}={SidebarOpen}\n")
                + (Window is { } place ? WindowKey + "=" + place + "\n" : string.Empty)
                + (HideFromCapture ? CaptureHiddenKey + "=True\n" : string.Empty)
                + (ThinkingOpen ? ThinkingOpenKey + "=True\n" : string.Empty)
                + Images.Lines()
                + (VaryGreetings ? GreetingsKey + "=True\n" : string.Empty)
                + (ThinkingHidden ? ThinkingHiddenKey + "=True\n" : string.Empty)
                + (ThinkingWindow ? string.Empty : ThinkingWindowKey + "=False\n")
                + (TodoOpen ? string.Empty : TodoOpenKey + "=False\n")
                + (KeepServer ? KeepServerKey + "=True\n" : string.Empty)
                + (LocalMenu is { } menu ? LocalMenuKey + "=" + string.Join('|', menu.Where(static id => id.Length > 0 && id.IndexOfAny(['|', '\n', '\r']) < 0)) + "\n" : string.Empty)
                + (Culture.Length > 0 ? CultureKey + "=" + Culture + "\n" : string.Empty)
                + (NewSessionFolder.Length > 0 ? FolderKey + "=" + NewSessionFolder + "\n" : string.Empty)
                + (IsProjectsFolder(ProjectsFolder) ? ProjectsKey + "=" + ProjectsFolder + "\n" : string.Empty)
                + (Appearance == Appearance.Default ? string.Empty : string.Concat(Appearance.Lines().Select(static line => line + "\n"))));
            File.Move(temporary, _file, overwrite: true);
            SaveFailed = false;
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            SaveFailed = true;
            try
            {
                File.Delete(temporary);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // Keep the original preferences intact even if the temporary file cannot be removed.
            }
        }
    }
}
