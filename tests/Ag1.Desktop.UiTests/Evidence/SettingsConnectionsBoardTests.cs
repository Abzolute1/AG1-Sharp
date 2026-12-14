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
    public async Task Connections_are_drawn_as_the_boards_draw_settings()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.section.connections", Ct)).Invoke();

        // MCP servers: the list; one opened with its error output; tested; a failed test; Remove asking first.
        await app.ElementAsync("mcp.server.notes", Ct);
        Keep(app, "mcp");
        (await app.ElementAsync("mcp.server.notes", Ct)).Invoke();
        await app.ElementAsync("mcp.server.notes.errors", Ct);
        Keep(app, "mcp-open");
        (await app.ElementAsync("mcp.server.notes.test", Ct)).Invoke();
        await UntilNamedAsync(app, "mcp.server.notes.result", "Worked.");
        Keep(app, "mcp-tested");
        (await app.ElementAsync("mcp.server.notes", Ct)).Invoke();
        (await app.ElementAsync("mcp.server.team-wiki", Ct)).Invoke();
        (await app.ElementAsync("mcp.server.team-wiki.test", Ct)).Invoke();
        await UntilNamedAsync(app, "mcp.server.team-wiki.result", "Did not work.");
        (await app.ElementAsync("mcp.server.team-wiki.remove", Ct)).Invoke();
        await app.ElementAsync("mcp.server.team-wiki.keep", Ct);
        Keep(app, "mcp-failed-and-remove");
        (await app.ElementAsync("mcp.server.team-wiki.keep", Ct)).Invoke();
        (await app.ElementAsync("mcp.server.team-wiki", Ct)).Invoke();

        // Add a server: a program with a variable, then an address with a header.
        (await app.ElementAsync("mcp.add", Ct)).Invoke();
        (await app.ElementAsync("mcp.add.name", Ct)).SetValue("tickets");
        (await app.ElementAsync("mcp.add.program", Ct)).SetValue(@"C:\tools\tickets-mcp.exe");
        (await app.ElementAsync("mcp.add.arguments", Ct)).SetValue("--project \"Team Alpha\"");
        (await app.ElementAsync("mcp.add.secret", Ct)).Invoke();
        await app.ElementAsync("mcp.add.secret.1.value", Ct);
        Keep(app, "mcp-add-program");
        (await app.ElementAsync("mcp.add.kind.address", Ct)).Select();
        await app.ElementAsync("mcp.add.address", Ct);
        Keep(app, "mcp-add-address");
        (await app.ElementAsync("mcp.add.cancel", Ct)).Invoke();

        // GitHub: connected; removed; the token's field opened.
        (await app.ElementAsync("settings.topic.github", Ct)).Invoke();
        await UntilNamedAsync(app, "secrets.provider.github.state", "Connected");
        Keep(app, "github");
        (await app.ElementAsync("secrets.provider.github.remove", Ct)).Invoke();
        (await app.ElementAsync("secrets.provider.github.add", Ct)).Invoke();
        await app.ElementAsync("secrets.provider.github.value", Ct);
        Keep(app, "github-add");

        // Web search: what it uses, nothing to set up.
        (await app.ElementAsync("settings.topic.web", Ct)).Invoke();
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

        (await app.ElementAsync("settings.topic.toolchains", Ct)).Invoke();
        await app.ElementAsync("toolchains.allow.node", Ct);
        Keep(app, "folders-toolchains");
        (await app.ElementAsync("toolchains.allow.node", Ct)).Invoke();
        await app.ElementAsync("toolchains.remove.node", Ct);
        Keep(app, "folders-toolchains-allowed");

        (await app.ElementAsync("settings.topic.tiers", Ct)).Invoke();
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

    private static Task<IReadOnlyList<Element>> UntilNamedAsync(DesktopApp app, string automationId, string start) =>
        app.UntilAsync(visible => visible.Any(element => string.Equals(element.AutomationId, automationId, StringComparison.Ordinal) && element.Name.StartsWith(start, StringComparison.Ordinal)), automationId + " " + start, Ct);

    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Captures);
        capture.Save(Path.Combine(Captures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
