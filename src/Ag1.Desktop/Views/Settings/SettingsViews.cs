namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Which view shows each page of Settings (the v13 boards' flat list). A page folds in what used to be its own topics: Local models holds
/// the Backends, Folders and tools the toolchains and what each tier can reach. <see cref="Key"/> names the view a page is shown in, and
/// <see cref="Make"/> makes it.
/// </summary>
internal static class SettingsViews
{
    /// <summary>The view a page is shown in: the page of the list it belongs to.</summary>
    public static string Key(string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return Presentation.Pages.SettingsSection.Of(page)?.Page ?? page;
    }

    /// <summary>Makes the view <paramref name="key"/> names, for the frame <paramref name="frame"/>.</summary>
    public static ISettingsTopicView Make(string key, SettingsPage frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return key switch
        {
            "settings" => new GeneralView(frame.Facts),
            "appearance" => new AppearanceView(),
            "models" => Models(frame),
            "models.local" => new StackedTopicView(new LocalModelsView(frame), new ImageSettings(cloud: false), new BackendsView()),
            "models.usage" => new UsageView(),
            "access" => new AccessView(),
            "models.agents" => new AgentsView(),
            "models.memories" => new MemoriesView(),
            "models.memory" => new MemoryView(),
            "models.skills" => new SkillsView(),
            "connections" => new McpPageView(),
            "connections.github" => new GitHubConnectionView(),
            "connections.web" => new WebSearchView(),
            "workspaces" => new StackedTopicView(new FoldersView(), new ToolchainsView(), new TiersView()),
            "keyboard" => new KeyboardView(),
            "about" => new AboutView(frame.Facts),
            "gallery" when Presentation.Pages.SettingsSection.GalleryShown => new GalleryView(),
            _ => new PendingTopicView(key),
        };
    }

    private static StackedTopicView Models(SettingsPage frame)
    {
        var providers = new ProvidersView { ShowsConnected = false };
        var menu = new ModelMenuView(providers);
        var defaults = new DefaultsView(() => frame.Context?.Nav.Show("models.local"));
        providers.RosterChanged += (_, _) => Faults.Run(() => Task.WhenAll(menu.ShowAsync("models"), defaults.ShowAsync("models")));
        return new StackedTopicView(menu, defaults, new ImageSettings(cloud: true), providers);
    }
}
