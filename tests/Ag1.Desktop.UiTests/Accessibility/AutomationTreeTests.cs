using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.UiTests.Accessibility;

/// <summary>
/// AC-6.03's tree walk (P6.4 contract 8; plan revision 70, C7): in every state the shell has so far (no Host; a Host with
/// a session selected; Settings), every element of the app a user acts on, rows made from data among them, carries an
/// automation id and a name, and no visible id repeats. The title bar, its system menu and its caption buttons are
/// Windows' own, not the app's (framework other than <c>XAML</c>); the walk shows they are all it leaves out.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class AutomationTreeTests
{
    /// <summary>
    /// What Windows draws around the app, by name: the title bar and its pane have none. A window that draws its own title bar
    /// (C32) also gets Windows' input sink for the non-client area, a Win32 window of Windows' own.
    /// </summary>
    private static readonly string[] WindowsFrame = ["", "System", "Minimize", "Maximize", "Restore", "Close", "Non Client Input Sink Window"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_Host_every_interactive_element_has_an_automation_id_and_a_name()
    {
        string data = TestManifest.CreateFolder("ag1s-desk-nohost-");
        try
        {
            await using DesktopApp app = await DesktopApp.LaunchAsync(data, Ct);
            await app.ElementAsync("state.start-host", Ct);

            AssertNamed(Element.Visible(app.Uia, app.Window));
        }
        finally
        {
            TestManifest.DeleteFolder(data);
        }
    }

    [Fact]
    public async Task With_a_session_selected_and_in_Settings_every_interactive_element_has_an_automation_id_and_a_name()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(DesktopHost.ThinkingAnswer("Checked the notes.", "They are in order.")));
        await host.PromptAsync(session, "Are the notes in order?");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.ElementAsync("session.state", Ct);
        await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.thinking.", StringComparison.Ordinal)), "the answer's thinking", Ct);

        IReadOnlyList<Element> selected = Element.Visible(app.Uia, app.Window);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.section.appearance", Ct)).Invoke();
        Element theme = await app.ElementAsync("settings.theme", Ct);
        Assert.Equal("Colour theme: Graphite", theme.Name, StringComparer.Ordinal);
        IReadOnlyList<Element> settings = Element.Visible(app.Uia, app.Window);

        AssertNamed(selected);
        Assert.Contains(selected, static element => string.Equals(element.AutomationId, "composer.input", StringComparison.Ordinal));
        Assert.Contains(selected, static element => string.Equals(element.Name, "The model's thinking for answer 1", StringComparison.Ordinal));
        AssertNamed(settings);
        Assert.Contains(settings, static element => string.Equals(element.AutomationId, "settings.theme", StringComparison.Ordinal));
        theme.Invoke();
        Assert.Equal("Tokyo", (await app.ElementAsync("settings.theme.tokyo", Ct)).Name, StringComparer.Ordinal);
    }

    private static void AssertNamed(IReadOnlyList<Element> visible)
    {
        Element[] interactive = [.. visible.Where(static element => element.IsInteractive && element.IsApps)];
        Assert.All(visible.Where(static element => element.IsInteractive && !element.IsApps), static element => Assert.Contains(element.Name, WindowsFrame, StringComparer.Ordinal));
        string[] unnamed = [.. interactive.Where(static element => string.IsNullOrWhiteSpace(element.AutomationId) || string.IsNullOrWhiteSpace(element.Name)).Select(static element => $"{element.ControlType} '{element.AutomationId}' '{element.Name}'")];

        Assert.NotEmpty(interactive);
        Assert.Empty(unnamed);
        Assert.Equal(interactive.Length, interactive.Select(static element => element.AutomationId).Distinct(StringComparer.Ordinal).Count());
    }
}
