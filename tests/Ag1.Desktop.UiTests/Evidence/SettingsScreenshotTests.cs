using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Settings of v11's stage D (Settings-v11), drawn by the real app as the owner, unseen (<see cref="OwnerApp"/>): every section as one
/// quiet column of rows, and the Models section with a provider's key field open, with a provider connected, and with the providers
/// still coming. Nothing types or presses a key; a key is never set through the app's own field here, and no key's text ever reaches
/// UI Automation. The captures are kept in <c>artifacts/ui/v11-stage-d</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SettingsScreenshotTests
{
    private const string Key = "sk-ant-canary-0123456789abcdef";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_section_of_Settings_is_one_quiet_column_of_rows_beside_a_slim_list()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await host.GrantAsync("notes");
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);

        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        await app.ElementAsync("settings.notifications", Ct);
        OwnerApp.Keep(app, "settings-general");
        await app.ElementAsync("settings.hello", Ct);

        foreach ((string entry, string shown, string name) in new[]
        {
            ("settings.models", "models.provider.anthropic", "settings-models"),
            ("settings.topic.local", "models.card.local", "settings-models-local"),
            ("settings.topic.defaults", "models.default", "settings-models-defaults"),
            ("settings.section.access", "settings.mode.interactive", "settings-access"),
            ("settings.section.folders", "workspaces.grant", "settings-folders"),
            ("settings.topic.toolchains", "settings.topic.toolchains", "settings-folders-toolchains"),
            ("settings.topic.github", "secrets.provider.github.add", "settings-folders-github"),
            ("settings.topic.tiers", "settings.topic.tiers", "settings-folders-tiers"),
            ("settings.section.appearance", "settings.theme.graphite", "settings-appearance"),
            ("settings.section.keyboard", "settings.keyboard", "settings-keyboard"),
            ("settings.section.about", "settings.about.version", "settings-about"),
        })
        {
            (await app.ElementAsync(entry, Ct)).Invoke();
            await app.ElementAsync(shown, Ct);
            OwnerApp.Keep(app, name);
        }

        // The Models section: Anthropic's key field opened in place; the providers not built yet are coming, with nothing to press.
        (await app.ElementAsync("settings.models", Ct)).Invoke();
        (await app.ElementAsync("models.provider.anthropic.add", Ct)).Invoke();
        await app.ElementAsync("secrets.provider.anthropic.value", Ct);
        IReadOnlyList<Element> shownRows = Element.Visible(app.Uia, app.Window);
        foreach (Element coming in shownRows.Where(static element => element.AutomationId.StartsWith("models.provider.", StringComparison.Ordinal) && element.Name.Contains(", Coming", StringComparison.Ordinal)))
        {
            Assert.DoesNotContain(shownRows, element => string.Equals(element.AutomationId, coming.AutomationId + ".add", StringComparison.Ordinal));
        }
        OwnerApp.Keep(app, "settings-models-add-key");
    }

    [Fact]
    public async Task A_provider_with_a_key_shows_only_that_it_is_connected_and_its_models()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        TestClient owner = await host.OwnerClientAsync();
        ProviderBody kept = await owner.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", System.Text.Encoding.UTF8.GetBytes(Key)));
        Assert.True(kept.Connected, kept.Check + " " + kept.CheckWords);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);

        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.models", Ct)).Invoke();
        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "models.provider.anthropic", StringComparison.Ordinal) && element.Name.StartsWith("Anthropic, Connected, ", StringComparison.Ordinal)), "Anthropic connected", Ct);
        Assert.DoesNotContain(shown, static element => element.Name.Contains("canary", StringComparison.Ordinal));
        Assert.DoesNotContain(shown, static element => string.Equals(element.AutomationId, "models.provider.anthropic.add", StringComparison.Ordinal));
        OwnerApp.Keep(app, "settings-models-connected");
    }
}
