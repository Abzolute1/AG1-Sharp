using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The visual evidence of v11's stage D menus (2026-12-03): the model menu with the models, their number keys, Effort and Manage; the
/// effort popover at two levels, moved through UI Automation's RangeValue pattern; and the access menu with each level the Host offers
/// in one line of what it does. The app is the owner, unseen (<see cref="OwnerApp"/>); nothing types or presses a key. The captures
/// are kept in <c>artifacts/ui/v11-stage-d</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class MenuScreenshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_model_menu_lists_the_models_and_its_effort_slider_moves_a_stop_and_sets_the_sessions_effort()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        TestClient owner = await host.OwnerClientAsync();

        // A key kept for Anthropic (unchecked, offline): its models are available, as they are to an owner with a key.
        _ = await owner.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", "sk-ant-evidence-0000000000"u8.ToArray()));
        string session = await OwnerApp.IdleAsync(host, "notes", "Tidy the notes");
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("claude-sonnet-5-5", Ag1.Domain.Ids.SessionId.Parse(session), "high"));
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        await OwnerApp.OpenAsync(app, session, Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.model", StringComparison.Ordinal) && element.Name.Contains("Sonnet 5.5, effort: High", StringComparison.Ordinal)), "the chip's model and level", Ct);
        OwnerApp.Keep(app, "composer-chip");

        (await app.ElementAsync("composer.model", Ct)).Invoke();
        await app.ElementAsync("composer.model.manage", Ct);
        OwnerApp.Keep(app, "model-menu");
        IReadOnlyList<Element> menu = await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.model.claude-sonnet-5-5", StringComparison.Ordinal)), "the models", Ct);
        Assert.Contains(menu, static element => string.Equals(element.AutomationId, "composer.model.claude-sonnet-5-5", StringComparison.Ordinal) && element.Name.EndsWith(", chosen", StringComparison.Ordinal) && element.ControlType == Windows.Win32.UI.Accessibility.UIA_CONTROLTYPE_ID.UIA_MenuItemControlTypeId);

        (await app.ElementAsync("composer.model.effort", Ct)).Invoke();
        // On screen, not only in the tree: the popover is open in place of the menu when the capture is taken.
        Element slider = (await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.model.effort.slider", StringComparison.Ordinal)), "the slider on screen", Ct))
            .First(static element => string.Equals(element.AutomationId, "composer.model.effort.slider", StringComparison.Ordinal));
        Assert.Equal(("High", 2d, Windows.Win32.UI.Accessibility.UIA_CONTROLTYPE_ID.UIA_SliderControlTypeId), (slider.ValueText, slider.RangeValue, slider.ControlType));
        OwnerApp.Keep(app, "effort-high");

        slider.SetRange(3);
        await app.Uia.UntilAsync(() => string.Equals(slider.ValueText, "Extra high", StringComparison.Ordinal) ? slider.Native : null, TimeSpan.FromSeconds(30), "the slider at Extra high", Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.model", StringComparison.Ordinal) && element.Name.Contains("effort: Extra high", StringComparison.Ordinal)), "the chip at Extra high", Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.model.effort.slider", StringComparison.Ordinal)), "the popover still open", Ct);
        OwnerApp.Keep(app, "effort-extra-high");

        ModelListBody listed = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(Ag1.Domain.Ids.SessionId.Parse(session)));
        Assert.Equal(("claude-sonnet-5-5", "xhigh"), (listed.InUse, listed.Effort));
    }

    [Fact]
    public async Task The_access_menu_offers_each_level_the_Host_has_in_one_line_of_what_it_does_then_Plan_and_Goal()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string session = await OwnerApp.IdleAsync(host, "notes", "Tidy the notes");
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        await OwnerApp.OpenAsync(app, session, Ct);

        (await app.ElementAsync("composer.access", Ct)).Invoke();
        IReadOnlyList<Element> menu = await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.access.goal", StringComparison.Ordinal)), "the levels", Ct);
        Assert.Equal(
            ["composer.access.standard", "composer.access.full-access", "composer.access.locked-down", "composer.access.plan", "composer.access.goal"],
            menu.Where(static element => element.AutomationId.StartsWith("composer.access.", StringComparison.Ordinal) && element.ControlType == Windows.Win32.UI.Accessibility.UIA_CONTROLTYPE_ID.UIA_MenuItemControlTypeId && !element.AutomationId.EndsWith(".settings", StringComparison.Ordinal)).Select(static element => element.AutomationId),
            StringComparer.Ordinal);
        Assert.Contains(menu, static element => string.Equals(element.AutomationId, "composer.access.standard", StringComparison.Ordinal) && element.Name.EndsWith(", chosen", StringComparison.Ordinal));
        OwnerApp.Keep(app, "access-menu");
    }
}
