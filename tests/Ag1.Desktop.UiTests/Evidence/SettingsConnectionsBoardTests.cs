using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Connections (MCP servers, GitHub, Web search) and Folders and tools, drawn by the real app as the owner, unseen, against its own Host,
/// each Host-backed page fed the scripted data of a debug build's <c>AG1S_DESKTOP_SAMPLES</c>: a server opened, tested and asked to be
/// removed, the add form for a program and for an address, GitHub's token connected, removed and being added, and the folders,
/// toolchains and tiers. No key or token is typed: only a server's name and program are set through UI Automation. No container is
/// started: the samples answer every grant. The captures are kept in <c>artifacts/ui/settings-v11</c>, to be compared by eye with the
/// boards.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SettingsConnectionsBoardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Captures => Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "settings-v11");

    private static Dictionary<string, string> Samples => new(StringComparer.Ordinal) { ["AG1S_DESKTOP_SAMPLES"] = "1" };

    [Fact]
    public async Task Models_exposes_the_custom_server_form_and_local_library_and_explains_an_invalid_address()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.models", Ct)).Invoke();
        await app.ElementAsync("models.search", Ct);
        Keep(app, "models-menu");

        await app.ElementAsync("models.add-provider", Ct);
        (await app.ElementAsync("models.custom-server", Ct)).Invoke();
        await app.ElementAsync("models.provider.address.save", Ct);
        (await app.ElementAsync("models.provider.address.value", Ct)).SetValue("not an address");
        (await app.ElementAsync("models.provider.address.save", Ct)).Invoke();
        await UntilNamedAsync(app, "models.provider.address.note", "That is not an address");
        Keep(app, "models-server-error");
        (await app.ElementAsync("models.provider.address.value", Ct)).SetValue("http://127.0.0.1:8888/v1");
        await app.UntilAsync(static visible => !visible.Any(static item =>
            string.Equals(item.AutomationId, "models.provider.address.note", StringComparison.Ordinal)), "the old validation warning to clear", Ct);

        (await SettingsScroll.PageAsync(app, "settings.topic.local", Ct)).Invoke();
        try
        {
            await app.ElementAsync("localmodels.add", Ct);
            (await app.ElementAsync("localmodels.model.qwen36-35b", Ct)).Invoke();
            await app.ElementAsync("localmodels.setting.contextLength", Ct);
        }
        catch (TimeoutException)
        {
            Keep(app, "local-library-timeout");
            throw;
        }
        Keep(app, "local-library");
    }

    [Fact]
    public async Task Connections_are_drawn_as_the_boards_draw_settings()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await SettingsScroll.PageAsync(app, "settings.topic.mcp", Ct)).Invoke();

        // MCP servers: the list; one opened with its error output; tested; a failed test; Remove asking first.
        await SettingsScroll.RevealAsync(app, "mcp.server.notes", Ct);
        Keep(app, "mcp");
        (await SettingsScroll.RevealAsync(app, "mcp.server.notes", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "mcp.server.notes.errors", Ct);
        Keep(app, "mcp-open");
        (await SettingsScroll.RevealAsync(app, "mcp.server.notes.test", Ct)).Invoke();
        await UntilNamedAsync(app, "mcp.server.notes.result", "Worked.");
        Keep(app, "mcp-tested");
        (await SettingsScroll.RevealAsync(app, "mcp.server.notes", Ct)).Invoke();
        (await SettingsScroll.RevealAsync(app, "mcp.server.team-wiki", Ct)).Invoke();
        (await SettingsScroll.RevealAsync(app, "mcp.server.team-wiki.test", Ct)).Invoke();
        await UntilNamedAsync(app, "mcp.server.team-wiki.result", "Did not work.");
        (await SettingsScroll.RevealAsync(app, "mcp.server.team-wiki.remove", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "mcp.server.team-wiki.keep", Ct);
        Keep(app, "mcp-failed-and-remove");
        (await SettingsScroll.RevealAsync(app, "mcp.server.team-wiki.keep", Ct)).Invoke();
        (await SettingsScroll.RevealAsync(app, "mcp.server.team-wiki", Ct)).Invoke();

        // Add a server: a program with a variable, then an address with a header.
        (await app.ElementAsync("mcp.add", Ct)).Invoke();
        (await SettingsScroll.RevealAsync(app, "mcp.add.name", Ct)).SetValue("tickets");
        (await SettingsScroll.RevealAsync(app, "mcp.add.program", Ct)).SetValue(@"C:\tools\tickets-mcp.exe");
        (await SettingsScroll.RevealAsync(app, "mcp.add.arguments", Ct)).SetValue("--project \"Team Alpha\"");
        (await SettingsScroll.RevealAsync(app, "mcp.add.secret", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "mcp.add.secret.1.value", Ct);
        await SettingsScroll.RevealAsync(app, "mcp.add.folder", Ct);
        Keep(app, "mcp-add-program");
        (await SettingsScroll.RevealAsync(app, "mcp.add.kind.address", Ct)).Select();
        await SettingsScroll.RevealAsync(app, "mcp.add.address", Ct);
        Assert.Null(app.Window.FindFirst(TreeScope.TreeScope_Descendants,
            app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, "mcp.add.secret.1.value")));
        (await SettingsScroll.RevealAsync(app, "mcp.add.secret", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "mcp.add.secret.2.value", Ct);
        Keep(app, "mcp-add-address");
        (await SettingsScroll.RevealAsync(app, "mcp.add.cancel", Ct)).Invoke();

        // GitHub: connected; removed; the token's field opened.
        (await SettingsScroll.PageAsync(app, "settings.topic.github", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "github.account", Ct);
        await SettingsScroll.RevealAsync(app, "github.access.default", Ct);
        Keep(app, "github");
        var scroll = (IUIAutomationScrollPattern)(await app.ElementAsync("settings.scroll", Ct)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        if (scroll.CurrentVerticallyScrollable != 0)
        {
            scroll.SetScrollPercent(-1, 15);
        }

        await SettingsScroll.RevealAsync(app, "github.repos.search", Ct);
        Keep(app, "github-repositories");
        if (scroll.CurrentVerticallyScrollable != 0)
        {
            scroll.SetScrollPercent(-1, 0);
        }

        (await SettingsScroll.RevealAsync(app, "github.disconnect", Ct)).Invoke();
        (await SettingsScroll.RevealAsync(app, "github.other", Ct)).Invoke();
        (await SettingsScroll.RevealAsync(app, "secrets.provider.github.add", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "secrets.provider.github.value", Ct);
        Keep(app, "github-add");

        // Web search: what it uses, nothing to set up.
        (await SettingsScroll.PageAsync(app, "settings.topic.web", Ct)).Invoke();
        await app.ElementAsync("web.fact.0", Ct);
        Keep(app, "web");
    }

    [Fact]
    public async Task Folders_and_tools_are_drawn_as_the_boards_draw_settings()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.section.folders", Ct)).Invoke();
        await app.ElementAsync("workspaces.list", Ct);
        Assert.True((await app.ElementAsync("workspaces.grant", Ct)).Enabled);
        Keep(app, "folders");

        // Toolchains and tier disclosures share the folder page.
        await app.ElementAsync("toolchains.allow.node", Ct);
        Keep(app, "folders-toolchains");
        (await app.ElementAsync("toolchains.allow.node", Ct)).Invoke();
        await app.ElementAsync("toolchains.remove.node", Ct);
        Keep(app, "folders-toolchains-allowed");

        IUIAutomationElement tier = await app.Uia.UntilAsync(
            () => app.Window.FindFirst(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_NamePropertyId, "T3 Web")),
            TimeSpan.FromSeconds(30),
            "the tier disclosure",
            Ct);
        Assert.NotNull(tier);
        Keep(app, "folders-tiers");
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

    private static Task<Element> UntilNamedAsync(DesktopApp app, string automationId, string start) =>
        SettingsScroll.RevealAsync(app, element => string.Equals(element.AutomationId, automationId, StringComparison.Ordinal) && element.Name.StartsWith(start, StringComparison.Ordinal), automationId + " " + start, Ct);

    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Captures);
        capture.Save(Path.Combine(Captures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
