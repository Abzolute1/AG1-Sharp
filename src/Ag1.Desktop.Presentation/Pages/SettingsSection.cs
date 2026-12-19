namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One page in the grouped Settings navigation. The window's page name shows it; older names and the first-run screen's lead to the page that now holds what they named
/// (<c>secrets</c> and <c>models.defaults</c> to Models, <c>models.backends</c> to Local models, the toolchains and the tiers to Folders
/// and tools). The session view and the first-run screen open Settings at a named page this way.
/// </summary>
/// <param name="Page">The page name the window's navigation shows it by.</param>
/// <param name="Label">Its name in the list, and its page's title.</param>
/// <param name="AutomationId">The automation id of its row in the list.</param>
/// <param name="Icon">Its 16 px icon, as path data.</param>
/// <param name="Wide">Whether its content takes the wide column (980 px) rather than the reading one (768 px).</param>
public sealed record SettingsSection(string Page, string Label, string AutomationId, string Icon, bool Wide = false)
{
    /// <summary>The sidebar group. Search results use the same page order, without group headings.</summary>
    public string Category => Page switch
    {
        "settings" or "appearance" or "keyboard" => "App",
        "models" or "models.local" or "models.agents" or "models.usage" => "Models and agents",
        "models.memories" or "models.memory" or "models.skills" => "Personalization",
        "connections" or "connections.github" or "connections.web" => "Integrations",
        "access" or "workspaces" or "about" => "System",
        _ => "Developer",
    };

    /// <summary>Keep lines readable even with a maximized window.</summary>
    public const double ColumnWidth = 768;

    /// <summary>The column of a page that needs the width, such as a table.</summary>
    public const double WideColumnWidth = 980;

    /// <summary>The gallery of every control in every state, shown only when the window is started with <see cref="GalleryShown"/>.</summary>
    public static SettingsSection Gallery { get; } = new("gallery", "Gallery", "settings.section.gallery", "M2.5,2.5 H13.5 V13.5 H2.5 Z M2.5,8 H13.5 M8,2.5 V13.5");

    /// <summary>The pages in keyboard navigation order.</summary>
    public static IReadOnlyList<SettingsSection> Areas { get; } =
    [
        new("settings", "General", "settings.section.general", "M10.2,8 A2.2,2.2 0 1 1 5.8,8 A2.2,2.2 0 1 1 10.2,8 M8,1.8 V3.8 M8,12.2 V14.2 M1.8,8 H3.8 M12.2,8 H14.2 M3.6,3.6 L5,5 M11,11 L12.4,12.4 M3.6,12.4 L5,11 M11,5 L12.4,3.6"),
        new("appearance", "Appearance", "settings.section.appearance", "M13.5,8 A5.5,5.5 0 1 1 2.5,8 A5.5,5.5 0 1 1 13.5,8 M8,2.5 A5.5,5.5 0 0 1 8,13.5 Z"),
        new("keyboard", "Keyboard", "settings.section.keyboard", "M3,4 H13 A1.5,1.5 0 0 1 14.5,5.5 V10.5 A1.5,1.5 0 0 1 13,12 H3 A1.5,1.5 0 0 1 1.5,10.5 V5.5 A1.5,1.5 0 0 1 3,4 Z M4,6.5 H5 M7.5,6.5 H8.5 M11,6.5 H12 M5,9.5 H11"),
        new("models", "Models", "settings.models", "M8,1.8 L13.4,4.8 V11.2 L8,14.2 L2.6,11.2 V4.8 Z M2.6,4.8 L8,7.8 L13.4,4.8 M8,7.8 V14.2"),
        new("models.local", "Local models", "settings.topic.local", "M3,3 H13 A1,1 0 0 1 14,4 V10 A1,1 0 0 1 13,11 H3 A1,1 0 0 1 2,10 V4 A1,1 0 0 1 3,3 Z M5.5,13.5 H10.5"),
        new("models.agents", "Agents", "settings.topic.agents", "M5.8,4.5 A1.8,1.8 0 1 1 2.2,4.5 A1.8,1.8 0 1 1 5.8,4.5 M13.8,4.5 A1.8,1.8 0 1 1 10.2,4.5 A1.8,1.8 0 1 1 13.8,4.5 M9.8,11.5 A1.8,1.8 0 1 1 6.2,11.5 A1.8,1.8 0 1 1 9.8,11.5 M4,6.3 V7.5 A2,2 0 0 0 6,9.5 H10 A2,2 0 0 0 12,7.5 V6.3"),
        new("models.usage", "Usage and cost", "settings.topic.usage", "M2.5,13.5 V9.5 M6,13.5 V6 M9.5,13.5 V7.5 M13,13.5 V2.5", Wide: true),
        new("models.memories", "Memories", "settings.topic.memories", "M4,2.5 H12 V13.5 L8,10.5 L4,13.5 Z"),
        new("models.memory", "Working memory", "settings.topic.memory", "M4,4 H12 A1.5,1.5 0 0 1 13.5,5.5 V10.5 A1.5,1.5 0 0 1 12,12 H4 A1.5,1.5 0 0 1 2.5,10.5 V5.5 A1.5,1.5 0 0 1 4,4 Z M5.5,4 V12 M8.5,4 V12"),
        new("models.skills", "Skills", "settings.topic.skills", "M8,4.2 C6.6,3.2 4.6,2.8 2.5,3 V12.5 C4.6,12.3 6.6,12.7 8,13.7 C9.4,12.7 11.4,12.3 13.5,12.5 V3 C11.4,2.8 9.4,3.2 8,4.2 Z M8,4.2 V13.7"),
        new("connections", "MCP servers", "settings.topic.mcp", "M3.5,3 H12.5 A1,1 0 0 1 13.5,4 V6 A1,1 0 0 1 12.5,7 H3.5 A1,1 0 0 1 2.5,6 V4 A1,1 0 0 1 3.5,3 Z M3.5,9 H12.5 A1,1 0 0 1 13.5,10 V12 A1,1 0 0 1 12.5,13 H3.5 A1,1 0 0 1 2.5,12 V10 A1,1 0 0 1 3.5,9 Z M5,5 H5.5 M5,11 H5.5"),
        new("connections.github", "GitHub", "settings.topic.github", "M6.1,3.6 A1.6,1.6 0 1 1 2.9,3.6 A1.6,1.6 0 1 1 6.1,3.6 M6.1,12.4 A1.6,1.6 0 1 1 2.9,12.4 A1.6,1.6 0 1 1 6.1,12.4 M13.1,5.6 A1.6,1.6 0 1 1 9.9,5.6 A1.6,1.6 0 1 1 13.1,5.6 M4.5,5.2 V10.8 M11.5,7.2 C11.5,9.4 9.3,9.8 7.3,10.1 C5.9,10.3 4.5,10.6 4.5,11.6"),
        new("connections.web", "Web search", "settings.topic.web", "M13.5,8 A5.5,5.5 0 1 1 2.5,8 A5.5,5.5 0 1 1 13.5,8 M2.5,8 H13.5 M8,2.5 C6,4.5 6,11.5 8,13.5 M8,2.5 C10,4.5 10,11.5 8,13.5"),
        new("access", "Access", "settings.section.access", "M8,2 L13,4 V8 C13,11 10.8,13 8,14 C5.2,13 3,11 3,8 V4 Z"),
        new("workspaces", "Folders and tools", "settings.section.folders", "M2,4.5 H6 L7.5,6 H14 V12.5 H2 Z"),
        new("about", "About", "settings.section.about", "M13.5,8 A5.5,5.5 0 1 1 2.5,8 A5.5,5.5 0 1 1 13.5,8 M8,7.2 V10.8 M8,5 V5.4"),
    ];

    /// <summary>
    /// The older page names and the first-run screen's, each with the page that holds what it names now, and the group of that page it
    /// names (empty for the page's top).
    /// </summary>
    public static IReadOnlyDictionary<string, (string Page, string Group)> Aliases { get; } = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        ["secrets"] = ("models", string.Empty),
        ["providers"] = ("models", string.Empty),
        ["models.defaults"] = ("models", "Defaults"),
        ["models.backends"] = ("models.local", "Backends"),
        ["local-models"] = ("models.local", string.Empty),
        ["workspaces.toolchains"] = ("workspaces", "Toolchains"),
        ["workspaces.tiers"] = ("workspaces", "What each tier can reach"),
    };

    /// <summary>
    /// Whether this window lists the gallery last: set once at start, and only by a debug build (<c>App</c> sets it under
    /// <c>#if DEBUG</c> from <c>AG1S_DESKTOP_SAMPLES</c>); false otherwise, so a release build never offers or opens it.
    /// </summary>
    public static bool GalleryShown { get; set; }

    /// <summary>The pages this window lists, in the list's order.</summary>
    public static IReadOnlyList<SettingsSection> All => GalleryShown ? [.. Areas, Gallery] : Areas;

    /// <summary>
    /// The page <paramref name="page"/> shows: the page itself, the page an older name leads to, or the page of the area the name starts
    /// with (<c>models.x</c> to Models); null when it is not one of Settings'.
    /// </summary>
    public static SettingsSection? Of(string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        string named = Aliases.TryGetValue(page, out (string Page, string Group) alias) ? alias.Page : page;
        return All.FirstOrDefault(section => string.Equals(section.Page, named, StringComparison.Ordinal))
            ?? All.FirstOrDefault(section => string.Equals(section.Page, named.Split('.')[0], StringComparison.Ordinal));
    }

    /// <summary>The group of its page <paramref name="page"/> names, such as "Backends" for <c>models.backends</c>; empty for the page's top.</summary>
    public static string GroupOf(string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return Aliases.TryGetValue(page, out (string Page, string Group) alias) ? alias.Group : string.Empty;
    }
}
