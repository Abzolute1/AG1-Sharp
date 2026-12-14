using Ag1.Desktop.UiTests.Support;

namespace Ag1.Desktop.UiTests.Settings;

/// <summary>
/// Where the focus is after a page of Settings is chosen in its list, read by the debug build's focus probe in an unseen window: the
/// list is made anew on every move, so the row chosen leaves the tree. Chosen with the pointer, the focus stays on the new row with
/// the pointer's state, so no ring is drawn anywhere; chosen with the keyboard, it stays there with the keyboard's state, so the ring is
/// on the row the person is on, never on the page's first control. Pressed without the focus (UI Automation's Invoke, the rig's way),
/// the focus is wherever it was: what the rig's pictures show is not what a person sees.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SettingsFocusUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Choosing_a_page_with_the_pointer_or_the_keyboard_keeps_the_focus_on_its_row_in_the_same_state()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string data = host.Options.DataDirectory;
        var environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_DESKTOP_FOCUS_PROBE"] = "1" };
        await using DesktopApp app = await DesktopApp.LaunchAsync(data, unseen: true, environment, Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", owner", StringComparison.Ordinal)), "the owner role", Ct);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        await app.ElementAsync("settings.title", Ct);

        string[] pointer = await ProbeAsync(app, data, "1.pointer", "settings.topic.local");
        Assert.Equal("settings.topic.local|Pointer|list", string.Join("|", pointer[..3]), StringComparer.Ordinal);

        string[] keyboard = await ProbeAsync(app, data, "2.keyboard", "settings.section.access");
        Assert.Equal("settings.section.access|Keyboard|list", string.Join("|", keyboard[..3]), StringComparer.Ordinal);

        string[] again = await ProbeAsync(app, data, "3.pointer", "settings.section.appearance");
        Assert.Equal("settings.section.appearance|Pointer|list", string.Join("|", again[..3]), StringComparer.Ordinal);
    }

    private static async Task<string[]> ProbeAsync(DesktopApp app, string data, string call, string row)
    {
        string folder = Path.Combine(data, "focus-probe");
        Directory.CreateDirectory(folder);
        string answer = Path.Combine(folder, Path.GetFileNameWithoutExtension(call) + ".focus");
        await File.WriteAllTextAsync(Path.Combine(folder, call + ".part"), row, Ct);
        File.Move(Path.Combine(folder, call + ".part"), Path.Combine(folder, call));
        _ = await app.Uia.UntilAsync(() => File.Exists(answer) ? answer : null, TimeSpan.FromSeconds(30), "the focus probe's answer to " + call, Ct);
        string[] read = (await File.ReadAllTextAsync(answer, Ct)).Split('\n');
        return read.Length >= 3 ? read : [.. read, "", "", ""];
    }
}
