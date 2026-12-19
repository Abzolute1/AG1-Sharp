using System.Runtime.InteropServices;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Models;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Ag1.Desktop.UiTests.Approvals;

/// <summary>
/// The approval sheet under UI Automation (AC-6.02; plan revision 83, design notes C28; the sheet since v11's stage
/// D, audit D12), with the real app against a real Host. The keyboard's test needs a window a person can see, the owner by the Host's own
/// rule (C27), and presses keys; the escapes' test presses none and runs unseen as the owner (<see cref="OwnerApp"/>). The desktop sends
/// the turn, and the sheet is driven as a person would drive it.
/// </summary>
[Collection(SerialTiming.Name)]
[Trait("Screen", "Shows")]
public sealed class ApprovalDialogTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Focus_opens_on_deny_enter_never_approves_approve_waits_for_the_request_read_through_and_escape_denies()
    {
        string content = string.Concat(Enumerable.Range(1, 120).Select(static line => $"line {line} of a long note\\n"));
        await using Setup setup = await Setup.StartAsync($$"""{"path":"long.txt","content":"{{content}}","expectedSha256":"absent"}""");
        DesktopApp app = setup.App;

        // Windows keeps the foreground for the window a person last used; UI Automation may hand it to the app, which then gives the
        // keyboard back to what the dialog focused when it opened.
        app.Window.SetFocus();
        await FocusedAsync(app, "approval.deny");
        Assert.False((await app.ElementAsync("approval.approve", Ct)).Enabled);

        // Full cards start open. The digest belongs to the end of the details, below
        // this long diff. Collapsing and reopening must never confer approval.
        Element details = await app.ElementAsync("approval.details", Ct);
        Assert.True(details.IsExpanded);
        details.Collapse();
        Assert.False((await app.ElementAsync("approval.approve", Ct)).Enabled);
        details.Expand();
        app.Window.SetFocus();
        (await app.ElementAsync("approval.deny", Ct)).Focus();
        await FocusedAsync(app, "approval.deny");

        // Enter on Deny denies nothing: every Enter is swallowed.
        Keyboard.Press(app, VIRTUAL_KEY.VK_RETURN);
        Assert.NotNull(await app.ElementAsync("approval.deny", Ct));

        // Before any scrolling, the long field is not yet read whole, and Approve stays disabled. (A jump past part of a field is
        // tested on ReadCoverage: scrolling through UI Automation animates, and the viewer passes over every part on its way.)
        await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "approval.read-hint") is { } hint && hint.Name.Contains("not yet read", StringComparison.Ordinal) ? hint : null, TimeSpan.FromSeconds(30), "a field still unread", Ct);
        Assert.False((await app.ElementAsync("approval.approve", Ct)).Enabled);

        // Read through, in steps shorter than the viewport, as a person scrolls (a step past a whole viewport would skip a strip, and
        // that strip would rightly stay unread): Approve is enabled; Enter on it still does nothing.
        for (int percent = 0; percent <= 100; percent += 5)
        {
            await ScrollAsync(app, await app.ElementAsync("approval.request", Ct), percent);
        }

        Element approve = await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "approval.approve") is { Enabled: true } enabled ? enabled : null, TimeSpan.FromSeconds(30), "Approve enabled", Ct);
        Assert.Matches("^Digest [0-9a-f]{12}$", (await app.ElementAsync("approval.digest", Ct)).Name);
        approve.Native.SetFocus();
        await FocusedAsync(app, "approval.approve");
        Keyboard.Press(app, VIRTUAL_KEY.VK_RETURN);
        Assert.NotNull(await app.ElementAsync("approval.approve", Ct));
        Assert.False(File.Exists(Path.Combine(setup.Workspace, "long.txt")));

        // Escape closes the dialog, which denies.
        Keyboard.Press(app, VIRTUAL_KEY.VK_ESCAPE);
        await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "approval.deny") is null ? app.Window : null, TimeSpan.FromSeconds(30), "the dialog closed", Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Not written.", StringComparison.Ordinal)), "the turn's end", Ct);
        Assert.False(File.Exists(Path.Combine(setup.Workspace, "long.txt")));
    }

    [Fact]
    public async Task A_request_read_whole_is_approved_with_its_hostile_text_shown_as_escapes()
    {
        await using Setup setup = await Setup.StartAsync("""{"path":"note.txt","content":"\u001b[2J\u202eevil\nApprove\n","expectedSha256":"absent"}""", unseen: true);
        DesktopApp app = setup.App;

        // Unseen and the owner (OwnerApp): this test presses no key, so it needs no window a person can see (v11, stage D).
        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("approval.field.", StringComparison.Ordinal) && element.Name.Contains("\u27e8ESC\u27e9", StringComparison.Ordinal)), "the escaped diff", Ct);
        Element diff = shown.First(static element => element.AutomationId.StartsWith("approval.field.", StringComparison.Ordinal) && element.Name.Contains("\u27e8ESC\u27e9", StringComparison.Ordinal));
        Assert.Contains("\u27e8U+202E\u27e9evil", diff.Name, StringComparison.Ordinal);
        Assert.DoesNotContain('\u202e', diff.Name);

        Element approve = await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "approval.approve") is { Enabled: true } enabled ? enabled : null, TimeSpan.FromSeconds(30), "Approve enabled", Ct);
        approve.Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Written.", StringComparison.Ordinal)), "the turn's end", Ct);
        Assert.True(File.Exists(Path.Combine(setup.Workspace, "note.txt")));
    }

    /// <summary>Scrolls the viewer to <paramref name="percent"/> and waits until it is there, as a person scrolls a step at a time.</summary>
    private static async Task ScrollAsync(DesktopApp app, Element viewer, double percent)
    {
        var pattern = (IUIAutomationScrollPattern)viewer.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        pattern.SetScrollPercent(-1, percent);
        await app.Uia.UntilAsync(() => Math.Abs(pattern.CurrentVerticalScrollPercent - percent) < 0.5 ? viewer.Native : null, TimeSpan.FromSeconds(30), "the request scrolled to " + percent + " %", Ct);
    }

    private static Task<Windows.Win32.UI.Accessibility.IUIAutomationElement> FocusedAsync(DesktopApp app, string automationId) =>
        app.Uia.UntilAsync(() => app.Uia.Automation.GetFocusedElement() is { } focused && string.Equals(Element.Of(focused).AutomationId, automationId, StringComparison.Ordinal) ? focused : null, TimeSpan.FromSeconds(30), "focus on '" + automationId + "'", Ct);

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

    /// <summary>A real Host judging the built app, the app seen and owner, and a turn it sent that waits on one write.</summary>
    private sealed class Setup : IAsyncDisposable
    {
        private DesktopHost? _host;
        private DesktopApp? _app;

        public DesktopApp App => _app!;

        public string Workspace { get; private set; } = string.Empty;

        public static async Task<Setup> StartAsync(string write, bool unseen = false)
        {
            var setup = new Setup();
            try
            {
                // The Host's own rule for the app, and the role asked for to this test's own clients (AppRuleVerifier, C27).
                setup._host = unseen ? await OwnerApp.HostAsync(Ct) : await DesktopHost.StartAsync(Ct);
                await setup._host.FullApprovalsAsync();
                string session = await setup._host.CreateSessionAsync(DesktopHost.Script(ModelScript.Call(("w1", "write", write)), ModelScript.Say(write.Contains("long.txt", StringComparison.Ordinal) ? "Not written." : "Written.")));
                await setup._host.SetModeAsync("locked-down");
                await setup._host.SelectTranscriptModelAsync(session);
                setup.Workspace = setup._host.WorkspaceOf(session);
                setup._app = await DesktopApp.LaunchAsync(setup._host.Options.DataDirectory, unseen, Ct);
                await setup._app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", owner", StringComparison.Ordinal)), "the owner role", Ct);
                (await setup._app.ElementAsync("sidebar.session." + session, Ct)).Select();
                Element composer = await setup._app.ElementAsync("composer.input", Ct);
                Type(composer, "Write it.");
                (await setup._app.ElementAsync("composer.send", Ct)).Invoke();
                await setup._app.ElementAsync("approval.deny", Ct);
                return setup;
            }
            catch
            {
                await setup.DisposeAsync();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_app is not null)
            {
                await _app.DisposeAsync();
            }

            if (_host is not null)
            {
                await _host.DisposeAsync();
            }

        }
    }
}
