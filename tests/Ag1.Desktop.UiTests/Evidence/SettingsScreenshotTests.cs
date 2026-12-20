using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Host.Tests.Support;
using Windows.Win32.UI.Accessibility;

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
            ("settings.models", "models.none", "settings-models-defaults"),
            ("settings.topic.local", "localmodels.add", "settings-models-local"),
            ("settings.section.access", "settings.mode.standard", "settings-access"),
            ("settings.section.folders", "workspaces.grant", "settings-folders"),
            ("settings.section.appearance", "settings.theme", "settings-appearance"),
            ("settings.section.keyboard", "settings.keyboard", "settings-keyboard"),
            ("settings.section.about", "settings.about.version", "settings-about"),
        })
        {
            (await SettingsScroll.PageAsync(app, entry, Ct)).Invoke();
            await SettingsScroll.RevealAsync(app, shown, Ct);
            if (name is "settings-folders")
            {
                // The grant button belongs to the header and appears before the actual folder list.
                await app.UntilAsync(static shown => shown.Any(static e => e.AutomationId is "workspaces.list" or "workspaces.empty"), "the folders to load", Ct);
                await WaitForToolchainsAsync(app);
            }

            OwnerApp.Keep(app, name);
        }

        (await SettingsScroll.PageAsync(app, "settings.section.folders", Ct)).Invoke();
        await WaitForToolchainsAsync(app);
        await SettingsScroll.RevealAsync(app, static item => string.Equals(item.Name, "Toolchains", StringComparison.Ordinal), "the toolchains heading", Ct);
        OwnerApp.Keep(app, "settings-folders-toolchains");
        await SettingsScroll.RevealAsync(app, static item => string.Equals(item.Name, "T3 Web", StringComparison.Ordinal), "the web tier", Ct);
        OwnerApp.Keep(app, "settings-folders-tiers");

        (await SettingsScroll.PageAsync(app, "settings.topic.github", Ct)).Invoke();
        (await app.ElementAsync("github.other", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "secrets.provider.github.add", Ct);
        OwnerApp.Keep(app, "settings-github");

        // The Models section: Anthropic's key field opened in place; the providers not built yet are coming, with nothing to press.
        (await app.ElementAsync("settings.models", Ct)).Invoke();
        (await SettingsScroll.RevealAsync(app, "models.provider.anthropic.add", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "secrets.provider.anthropic.value", Ct);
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
        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "models.provider.anthropic.group", StringComparison.Ordinal) && element.Name.StartsWith("Anthropic, Connected", StringComparison.Ordinal)), "Anthropic connected", Ct);
        Assert.Contains(shown, static element => string.Equals(element.AutomationId, "models.menu.claude-sonnet-5-5", StringComparison.Ordinal));
        Assert.DoesNotContain(shown, static element => element.Name.Contains("canary", StringComparison.Ordinal));
        Assert.DoesNotContain(shown, static element => string.Equals(element.AutomationId, "models.provider.anthropic.add", StringComparison.Ordinal));
        OwnerApp.Keep(app, "settings-models-connected");
    }

    // Folder grants and toolchain discovery run independently. The page can still be showing
    // a progress ring below the grants. The ready list can also be below the fold.
    private static async Task WaitForToolchainsAsync(DesktopApp app)
    {
        IUIAutomation automation = app.Uia.Automation;
        IUIAutomationCondition ready = automation.CreateOrCondition(
            automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, "toolchains.list"),
            automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, "toolchains.empty"));
        await app.Uia.UntilAsync(() => app.Window.FindFirst(TreeScope.TreeScope_Descendants, ready),
            TimeSpan.FromSeconds(60), "the toolchain list or its empty state", Ct);
    }
}
