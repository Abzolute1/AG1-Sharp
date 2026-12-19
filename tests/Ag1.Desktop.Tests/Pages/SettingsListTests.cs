using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Settings keeps stable page IDs, predictable keyboard order and links to individual settings.
/// </summary>
public sealed class SettingsListTests
{
    [Fact]
    public void The_nav_groups_related_pages_with_stable_icons_and_unique_automation_ids()
    {
        Assert.Equal(
            ["settings", "appearance", "keyboard", "models", "models.local", "models.agents", "models.usage", "models.memories", "models.memory", "models.skills", "connections", "connections.github", "connections.web", "access", "workspaces", "about"],
            SettingsSection.Areas.Select(static page => page.Page),
            StringComparer.Ordinal);
        Assert.Equal(["App", "Models and agents", "Personalization", "Integrations", "System"], SettingsSection.Areas.Select(static page => page.Category).Distinct(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.All(SettingsSection.Areas.GroupBy(static page => page.Category, StringComparer.Ordinal), static group =>
        {
            int first = SettingsSection.Areas.ToList().IndexOf(group.First());
            Assert.Equal(group, SettingsSection.Areas.Skip(first).Take(group.Count()));
        });
        Assert.All(SettingsSection.Areas, static page => Assert.False(string.IsNullOrWhiteSpace(page.Icon), page.Label));
        Assert.Equal(SettingsSection.Areas.Count, SettingsSection.Areas.Select(static page => page.AutomationId).Distinct(StringComparer.Ordinal).Count());

        // The automation ids the UI tests already reach the pages by are kept.
        Assert.Equal(
            ("settings.section.general", "settings.models", "settings.topic.local", "settings.topic.mcp", "settings.section.folders"),
            (SettingsSection.Of("settings")!.AutomationId, SettingsSection.Of("models")!.AutomationId, SettingsSection.Of("models.local")!.AutomationId, SettingsSection.Of("connections")!.AutomationId, SettingsSection.Of("workspaces")!.AutomationId));
    }

    [Fact]
    public void Only_the_pages_that_need_the_width_take_the_wide_column()
    {
        Assert.Equal(["models.usage"], SettingsSection.Areas.Where(static page => page.Wide).Select(static page => page.Page), StringComparer.Ordinal);
        Assert.Equal((768d, 980d), (SettingsSection.ColumnWidth, SettingsSection.WideColumnWidth));
    }

    [Theory]
    [InlineData("secrets", "models", "")]
    [InlineData("providers", "models", "")]
    [InlineData("models.defaults", "models", "Defaults")]
    [InlineData("models.backends", "models.local", "Backends")]
    [InlineData("local-models", "models.local", "")]
    [InlineData("workspaces.toolchains", "workspaces", "Toolchains")]
    [InlineData("workspaces.tiers", "workspaces", "What each tier can reach")]
    [InlineData("models.local", "models.local", "")]
    [InlineData("access", "access", "")]
    [InlineData("keyboard", "keyboard", "")]
    [InlineData("models.unknown", "models", "")]
    public void A_deep_link_lands_on_the_page_that_holds_what_it_names(string link, string page, string group)
    {
        Assert.Equal(page, SettingsSection.Of(link)!.Page);
        Assert.Equal(group, SettingsSection.GroupOf(link));
    }

    [Fact]
    public void The_first_run_choices_land_on_Models_and_on_Local_models()
    {
        // The two buttons of the first-run screen (FirstRunView): a provider's key, or a model on this PC.
        Assert.Equal("models", SettingsSection.Of(FirstRun.PageOf("providers", "models"))!.Page);
        Assert.Equal("models.local", SettingsSection.Of(FirstRun.PageOf("local-models", "localmodels", "local", "models"))!.Page);
        Assert.Null(SettingsSection.Of("record"));
    }

    [Fact]
    public void Search_finds_a_page_by_its_name_and_a_setting_by_its_words_in_the_lists_order()
    {
        IReadOnlyList<SettingsHit> zoom = SettingsIndex.Find("zoom");
        Assert.Equal(("appearance", "Interface size"), (zoom.Single().Page.Page, zoom.Single().Settings.Single().Name));

        IReadOnlyList<SettingsHit> size = SettingsIndex.Find("SIZE");
        Assert.Equal(["Interface size", "Text size", "Code text size"], size.Single(static hit => string.Equals(hit.Page.Page, "appearance", StringComparison.Ordinal)).Settings.Select(static entry => entry.Name), StringComparer.Ordinal);

        // A page's name alone is a hit, with no setting under it.
        SettingsHit keyboard = SettingsIndex.Find("keyboard")[0];
        Assert.Equal("keyboard", keyboard.Page.Page);

        // Every word must be found; the order of the pages is the list's.
        Assert.Empty(SettingsIndex.Find("zoom llama"));
        Assert.Equal(SettingsSection.Areas.Where(page => SettingsIndex.Find("model").Any(hit => hit.Page == page)).Select(static page => page.Page), SettingsIndex.Find("model").Select(static hit => hit.Page.Page), StringComparer.Ordinal);
        Assert.Empty(SettingsIndex.Find("   "));
        Assert.Empty(SettingsIndex.Find("no such words anywhere"));
    }

    [Fact]
    public void Every_page_has_something_to_find_and_every_entry_names_a_page_of_the_list()
    {
        Assert.All(SettingsSection.Areas, static page => Assert.Contains(SettingsIndex.All, entry => string.Equals(entry.Page, page.Page, StringComparison.Ordinal)));
        Assert.All(SettingsIndex.All, static entry => Assert.Contains(SettingsSection.Areas, page => string.Equals(page.Page, entry.Page, StringComparison.Ordinal)));
        Assert.Equal(SettingsIndex.All.Count, SettingsIndex.All.Select(static entry => entry.Page + "|" + entry.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("hide-this-window-from-screenshots", SettingsIndex.All.Single(static entry => string.Equals(entry.Name, "Hide this window from screenshots", StringComparison.Ordinal)).Key);
    }

    [Theory]
    [InlineData("tavily", "connections.web", "Tavily key")]
    [InlineData("brave", "connections.web", "Brave Search key")]
    [InlineData("region", "connections.web", "Search")]
    [InlineData("favicon", "connections.web", "Site icons")]
    [InlineData("Qwen Image", "models.local", "Local images")]
    [InlineData("turbo", "models.local", "Local images")]
    [InlineData("keep server", "models.local", "Chat model server")]
    public void This_week_s_settings_are_found_by_their_headings(string query, string page, string heading)
    {
        SettingsHit hit = SettingsIndex.Find(query).Single(found => string.Equals(found.Page.Page, page, StringComparison.Ordinal));

        Assert.Contains(hit.Settings, entry => string.Equals(entry.Name, heading, StringComparison.Ordinal));
    }
}
