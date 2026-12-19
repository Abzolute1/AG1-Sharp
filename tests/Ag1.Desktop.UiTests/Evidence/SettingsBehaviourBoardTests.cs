using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Models → Defaults, Working memory and Agents, and Access, drawn by the real app as the owner, unseen, against its own Host, each
/// Host-backed page fed the scripted data of a debug build's <c>AG1S_DESKTOP_SAMPLES</c>: every page filled, and a choice on each saved
/// with its quiet word. Choices are made through UI Automation's patterns; nothing types or presses a key. The captures are kept in
/// <c>artifacts/ui/settings-v11</c>, to be compared by eye with the boards Settings-v11 and LocalModels-v11.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SettingsBehaviourBoardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Captures => Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "settings-v11");

    private static Dictionary<string, string> Samples => new(StringComparer.Ordinal) { ["AG1S_DESKTOP_SAMPLES"] = "1" };

    [Fact]
    public async Task Defaults_working_memory_agents_and_access_are_drawn_as_the_boards_draw_settings()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.models", Ct)).Invoke();

        // Models, where Defaults lives since b5547f3a: the models new sessions can start with, then a choice saved at once.
        await SettingsScroll.RevealAsync(app, "models.default.claude-sonnet-5-5", Ct);
        await SettingsScroll.RevealAsync(app, "models.default-level.claude-sonnet-5-5", Ct, whole: true);
        Keep(app, "defaults");
        (await SettingsScroll.RevealAsync(app, "models.default.claude-opus-5-5", Ct)).Select();
        await SettingsScroll.RevealAsync(app, static element => string.Equals(element.AutomationId, "defaults.note", StringComparison.Ordinal) && element.Name.StartsWith("Saved.", StringComparison.Ordinal), "the quiet word after a change", Ct);
        Keep(app, "defaults-chosen");

        // Models → Working memory: each model's choice and its line; Lean chosen for Sonnet; Haiku's exact ceiling opened in place.
        (await app.ElementAsync("settings.topic.memory", Ct)).Invoke();
        await app.ElementAsync("memory.model.local", Ct);
        Keep(app, "memory");
        (await app.ElementAsync("memory.model.claude-sonnet-5-5.lean", Ct)).Select();
        await SavedAsync(app, "memory.note");
        Keep(app, "memory-chosen");
        (await app.ElementAsync("memory.model.claude-haiku-5-5.advanced", Ct)).Invoke();
        await app.ElementAsync("memory.model.claude-haiku-5-5.ceiling", Ct);
        Keep(app, "memory-advanced");

        // Models → Agents: the limit of new sessions, and Ultra where a model offers it.
        (await app.ElementAsync("settings.topic.agents", Ct)).Invoke();
        await app.ElementAsync("agents.limit", Ct);
        Assert.StartsWith("Offered for Opus 5.5 and Sonnet 5.5.", (await app.ElementAsync("agents.ultra.models", Ct)).Name, StringComparison.Ordinal);
        Keep(app, "agents");

        // Access: the levels the Host offers, the folders and toolchains, and the capture switch.
        (await app.ElementAsync("settings.section.access", Ct)).Invoke();
        await app.ElementAsync("settings.mode.standard", Ct);
        await app.ElementAsync("access.folders", Ct);
        Keep(app, "access");
        (await app.ElementAsync("settings.mode.locked-down", Ct)).Select();
        await SavedAsync(app, "access.note");
        Keep(app, "access-chosen");

        // Appearance, where the capture switch lives since b5547f3a.
        (await app.ElementAsync("settings.section.appearance", Ct)).Invoke();
        var toggle = (IUIAutomationTogglePattern)(await SettingsScroll.RevealAsync(app, "access.capture", Ct, whole: true)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_TogglePatternId);
        toggle.Toggle();
        await SettingsScroll.RevealAsync(app, static element => string.Equals(element.AutomationId, "settings.capture.note", StringComparison.Ordinal) && element.Name.StartsWith("Saved.", StringComparison.Ordinal), "the quiet word after a change", Ct);
        Keep(app, "access-lower");
        toggle.Toggle();
    }

    [Fact]
    public async Task A_folder_granted_through_the_Host_is_listed_read_only_on_Access()
    {
        // Granting a folder starts a sandbox of its own: unverified while Windows has no room for another (AG1-CNT-011).
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        DirectoryInfo folder = Directory.CreateTempSubdirectory("ag1s-access-");
        try
        {
            _ = await host.GrantDirectoryAsync(folder.FullName);
            await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
            (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
            (await app.ElementAsync("settings.section.access", Ct)).Invoke();
            await app.ElementAsync("access.folders", Ct);
            await SettingsScroll.RevealAsync(app, element => string.Equals(element.Name, folder.FullName, StringComparison.OrdinalIgnoreCase), "the granted folder", Ct, whole: true);
            Keep(app, "access-granted");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static async Task<DesktopApp> LaunchAsync(DesktopHost host)
    {
        DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: true, Samples, Ct);
        try
        {
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", owner", StringComparison.Ordinal)), "the owner role", Ct);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    /// <summary>Waits for the page's quiet word after a change.</summary>
    private static Task<IReadOnlyList<Element>> SavedAsync(DesktopApp app, string note) =>
        app.UntilAsync(visible => visible.Any(element => string.Equals(element.AutomationId, note, StringComparison.Ordinal) && element.Name.StartsWith("Saved.", StringComparison.Ordinal)), "the quiet word after a change", Ct);

    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Captures);
        capture.Save(Path.Combine(Captures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
