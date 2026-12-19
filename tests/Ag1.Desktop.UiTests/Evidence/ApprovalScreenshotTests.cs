using System.Runtime.InteropServices;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The minimal approval surface drawn (plan revision 97, design notes C41; since v11's stage D the sheet, audit
/// D12), for the shell command the owner saw on 2026-11-24: the question, the command the model gave and one line of where it runs,
/// Details closed; then Details open with the interpreter, the command line the Host derives and the digest. Approve does not wait for
/// Details. The app is the owner, unseen (<see cref="OwnerApp"/>); the message is put in and sent through UI Automation's patterns.
/// The pictures are kept in <c>artifacts/ui/P6</c> for the owner's review.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class ApprovalScreenshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_shell_commands_dialog_shows_the_command_and_keeps_what_the_host_fixed_under_details()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Call(("c1", "shell", """{"command":"Get-ChildItem -Name"}""")), ModelScript.Say("Listed.")));
        await host.SetModeAsync("locked-down");
        await host.SelectTranscriptModelAsync(session);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        Type(await app.ElementAsync("composer.input", Ct), "List the files.");
        (await app.ElementAsync("composer.send", Ct)).Invoke();

        Element approve = await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "approval.approve") is { Enabled: true } enabled ? enabled : null, TimeSpan.FromSeconds(30), "Approve enabled without opening Details", Ct);
        IReadOnlyList<Element> shown = await app.UntilAsync(static _ => true, "the sheet", Ct);
        Element details = await app.ElementAsync("approval.details", Ct);
        Assert.False(details.IsExpanded);
        Assert.Contains("Run a command in the sandbox", details.Name, StringComparison.Ordinal);
        Assert.DoesNotContain(shown, static element => element.Name.StartsWith("Interpreter: ", StringComparison.Ordinal));
        Assert.DoesNotContain(shown, static element => string.Equals(element.AutomationId, "approval.countdown", StringComparison.Ordinal));
        Keep(app, "approval-shell");

        details.Expand();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Command: Get-ChildItem -Name", StringComparison.Ordinal)), "the exact command", Ct);
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("Interpreter: ", StringComparison.Ordinal)), "the details", Ct);
        Assert.Matches("^Digest [0-9a-f]{12}$", (await app.ElementAsync("approval.digest", Ct)).Name);
        Keep(app, "approval-shell-details");

        approve.Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Listed.", StringComparison.Ordinal)), "the turn's end", Ct);
    }

    private static void Keep(DesktopApp app, string name)
    {
        // A turn that waits on the question keeps its working line moving, so the window never stands still: it is taken as it is.
        WindowCapture capture = WindowCapture.Of(app.Window.CurrentNativeWindowHandle);
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "P6");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }

    private static unsafe void Type(Element box, string text)
    {
        nint value = Marshal.StringToBSTR(text);
        try
        {
            ((IUIAutomationValuePattern)box.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ValuePatternId)).SetValue(new Windows.Win32.Foundation.BSTR((char*)value));
        }
        finally
        {
            Marshal.FreeBSTR(value);
        }
    }
}
