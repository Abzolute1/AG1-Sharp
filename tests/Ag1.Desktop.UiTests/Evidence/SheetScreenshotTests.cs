using System.Security.Cryptography;
using System.Text;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Models;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The approval sheet of v11's stage D (audit D12) and the plan strip, drawn by the real app as the owner, unseen, against a real Host
/// whose turns ask for real (<see cref="OwnerApp"/>): a shell command, an edit with its diff, a long request before and after it is read
/// through, a request that has expired, two waiting at once, and a plan waiting for review. Every step goes through UI Automation's
/// patterns (Value, Invoke, Select, ExpandCollapse, Scroll); nothing presses a key, and the keyboard's rules are held by
/// <c>SheetKeys</c>' tests. The rules of §7.10 each test asserts are named where they are. The captures are kept in
/// <c>artifacts/ui/v11-stage-d</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SheetScreenshotTests
{
    private const string Command = """{"command":"dotnet test tests/Parser.Tests --filter ErrorCodes"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_shell_command_is_the_hero_with_one_plain_sentence_and_what_the_Host_fixed_under_Details()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await host.FullApprovalsAsync();
        string session = await host.CreateSessionInAsync("parser", DesktopHost.Script(ModelScript.Call(("c1", "shell", Command)), ModelScript.Say("Not run.")));
        await host.SetModeAsync("locked-down");
        await host.SelectTranscriptModelAsync(session);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct, keyboard: true);
        await OwnerApp.OpenAsync(app, session, Ct);
        await OwnerApp.SendAsync(app, "Run the parser's error code tests.", Ct);

        // Rule 1: a request shown whole at once is read; rule 4: the focus opens on Deny.
        Element approve = await EnabledAsync(app);
        IReadOnlyList<Element> shown = await app.UntilAsync(static _ => true, "the sheet", Ct);
        Assert.Contains(shown, static element => element.AutomationId.StartsWith("approval.field.", StringComparison.Ordinal) && string.Equals(element.Name, "Command: dotnet test tests/Parser.Tests --filter ErrorCodes", StringComparison.Ordinal));
        Assert.StartsWith("Runs contained", Named(shown, "approval.sentence").Name, StringComparison.Ordinal);
        Assert.Contains(shown, static element => element.Name.StartsWith("Interpreter: ", StringComparison.Ordinal));
        Assert.Equal("approval.deny", Element.Of(app.Uia.Automation.GetFocusedElement()).AutomationId);
        OwnerApp.Keep(app, "approval-shell", settled: false);

        // Rule 3: the digest's first 12 hex digits, and its copy control, under Details.
        Element details = await app.ElementAsync("approval.details", Ct);
        Assert.True(details.IsExpanded);
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("Interpreter: ", StringComparison.Ordinal)), "the details", Ct);
        Assert.Matches("^Digest [0-9a-f]{12}$", (await app.ElementAsync("approval.digest", Ct)).Name);
        Assert.Equal("Covers: this exact command, once", (await app.ElementAsync("approval.covers", Ct)).Name);
        await app.ElementAsync("approval.copy-digest", Ct);
        Assert.True(approve.Native.CurrentIsEnabled != 0);
        OwnerApp.Keep(app, "approval-shell-details", settled: false);

        (await app.ElementAsync("approval.deny", Ct)).Invoke();
        await GoneAsync(app);
    }

    [Fact]
    public async Task A_write_shows_its_change_as_a_diff_whose_counts_are_the_only_colour()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await host.FullApprovalsAsync();
        const string Before = "# Notes\n## 2026-11-28\n- call the plumber (no date??)\n";
        string session = await host.CreateSessionInAsync("notes", null);
        string workspace = host.WorkspaceOf(session);
        await File.WriteAllTextAsync(Path.Combine(workspace, "NOTES.md"), Before, Ct);
        string sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Before)));
        string write = $$"""{"path":"NOTES.md","content":"# Notes\n## Summary\nTwelve notes, newest first. Three are undated.\n## 2026-11-28\n- Call the plumber about the upstairs tap\n","expectedSha256":"{{sha}}"}""";
        string scripted = await host.CreateSessionInAsync("notes", DesktopHost.Script(ModelScript.Call(("w1", "write", write)), ModelScript.Say("Not written.")));
        await host.SetModeAsync("locked-down");
        await host.SelectTranscriptModelAsync(scripted);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        await OwnerApp.OpenAsync(app, scripted, Ct);
        await OwnerApp.SendAsync(app, "Put a summary on top of the notes.", Ct);

        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("Diff: ", StringComparison.Ordinal)), "the diff", Ct);
        Assert.Contains(shown, static element => string.Equals(element.Name, "3 lines added", StringComparison.Ordinal));
        Assert.Contains(shown, static element => string.Equals(element.Name, "1 line removed", StringComparison.Ordinal));
        Assert.Equal("Write this file?", Named(shown, "approval.heading").Name);
        OwnerApp.Keep(app, "approval-edit-diff", settled: false);

        (await app.ElementAsync("approval.deny", Ct)).Invoke();
        await GoneAsync(app);
    }

    [Fact]
    public async Task A_long_request_keeps_Approve_off_until_it_is_read_through_to_its_end()
    {
        string content = string.Concat(Enumerable.Range(1, 120).Select(static line => $"line {line} of a long note\\n"));
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await host.FullApprovalsAsync();
        string session = await host.CreateSessionInAsync("notes", DesktopHost.Script(ModelScript.Call(("w1", "write", $$"""{"path":"long.txt","content":"{{content}}","expectedSha256":"absent"}""")), ModelScript.Say("Not written.")));
        await host.SetModeAsync("locked-down");
        await host.SelectTranscriptModelAsync(session);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        await OwnerApp.OpenAsync(app, session, Ct);
        await OwnerApp.SendAsync(app, "Write the long note.", Ct);

        // Rule 1: not read yet, so Approve is off, the sheet says what is left and offers to show more.
        await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "approval.read-hint") is { } hint && hint.Name.Contains("not yet read", StringComparison.Ordinal) ? hint : null, TimeSpan.FromSeconds(30), "a field still unread", Ct);
        Assert.False((await app.ElementAsync("approval.approve", Ct)).Enabled);
        await app.ElementAsync("approval.more", Ct);
        OwnerApp.Keep(app, "approval-long-unread", settled: false);

        await ReadThroughAsync(app);
        await EnabledAsync(app);
        Assert.Null(Element.Find(app.Uia, app.Window, "approval.more"));
        OwnerApp.Keep(app, "approval-long-read", settled: false);

        (await app.ElementAsync("approval.deny", Ct)).Invoke();
        await GoneAsync(app);
    }

    [Fact]
    public async Task A_request_whose_time_ran_out_says_no_approval_can_be_applied_and_Approve_is_off()
    {
        // The Host's clock stands an hour back: on the app's own clock the request's expiry has passed when it arrives.
        await using DesktopHost host = await DesktopHost.StartAsync(new Ag1.Host.Tests.Support.FixedVerifier(), HostPins.Fresh(TimeProvider.System.GetUtcNow().AddHours(-1)), Ct);
        await host.FullApprovalsAsync();
        string session = await host.CreateSessionInAsync("parser", DesktopHost.Script(ModelScript.Call(("c1", "shell", Command)), ModelScript.Say("Not run.")));
        await host.SetModeAsync("locked-down");
        await host.SelectTranscriptModelAsync(session);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        await OwnerApp.OpenAsync(app, session, Ct);
        await OwnerApp.SendAsync(app, "Run the parser's error code tests.", Ct);

        // Rule 5.
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "approval.countdown", StringComparison.Ordinal) && string.Equals(element.Name, "This request has expired. No approval can be applied.", StringComparison.Ordinal)), "the expiry", Ct);
        Assert.False((await app.ElementAsync("approval.approve", Ct)).Enabled);
        OwnerApp.Keep(app, "approval-expired", settled: false);

        (await app.ElementAsync("approval.deny", Ct)).Invoke();
        await GoneAsync(app);
    }

    [Fact]
    public async Task Two_requests_waiting_say_1_of_2_and_the_second_takes_the_firsts_place_once_it_is_answered()
    {
        // Two at once on one window, as when the owner asked to change the access and a session's turn asked before they answered.
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await host.FullApprovalsAsync();
        string session = await host.CreateSessionInAsync("parser", DesktopHost.Script(ModelScript.Call(("c1", "shell", Command)), ModelScript.Say("Not run.")));
        await host.SetModeAsync("locked-down");
        await host.SelectTranscriptModelAsync(session);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        await OwnerApp.OpenAsync(app, session, Ct);
        (await app.ElementAsync("composer.access", Ct)).Invoke();
        (await app.ElementAsync("composer.access.standard", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "approval.heading", StringComparison.Ordinal) && string.Equals(element.Name, "Change the session's mode?", StringComparison.Ordinal)), "the session access question", Ct);

        // The sheet holds the keyboard and the pointer; UI Automation's patterns still reach the window behind, as a test's setup.
        await OwnerApp.SendAsync(app, "Run the parser's error code tests.", Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "approval.position", StringComparison.Ordinal) && string.Equals(element.Name, "1 of 2", StringComparison.Ordinal)), "1 of 2", Ct);
        OwnerApp.Keep(app, "approval-queue", settled: false);

        (await app.ElementAsync("approval.deny", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Command: dotnet test tests/Parser.Tests --filter ErrorCodes", StringComparison.Ordinal)) && !visible.Any(static element => string.Equals(element.AutomationId, "approval.position", StringComparison.Ordinal)), "the second request alone", Ct);
        OwnerApp.Keep(app, "approval-queue-second", settled: false);
        (await app.ElementAsync("approval.deny", Ct)).Invoke();
        await GoneAsync(app);
    }
    [Fact]
    public async Task A_plan_waits_in_a_strip_on_the_composer_and_Review_opens_it_in_the_sheet()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await host.FullApprovalsAsync();
        string session = await host.CreateSessionInAsync("notes", DesktopHost.Script(
            ModelScript.Call(("p1", "submit_plan", """{"op":"add","items":[{"text":"Sort the twelve notes and add a five-line summary","produces":["NOTES.md"],"check":"Count the dated and undated notes","expect":"Twelve dated notes and three undated notes"}]}""")),
            ModelScript.Call(("p2", "submit_plan", """{"op":"submit","title":"Tidy the notes"}""")),
            ModelScript.Say("Sent back.")));
        await host.SelectTranscriptModelAsync(session);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        await OwnerApp.OpenAsync(app, session, Ct);
        (await app.ElementAsync("composer.access", Ct)).Invoke();
        (await app.ElementAsync("composer.access.plan", Ct)).Invoke();
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "composer.access.plan", StringComparison.Ordinal)), "the plan selection to settle", Ct);
        await OwnerApp.SendAsync(app, "Tidy the notes.", Ct);

        await app.ElementAsync("composer.plan.review", Ct);
        Assert.Null(Element.Find(app.Uia, app.Window, "approval.dialog"));
        OwnerApp.Keep(app, "plan-strip", settled: false);

        (await app.ElementAsync("composer.plan.review", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "approval.heading", StringComparison.Ordinal) && string.Equals(element.Name, "Accept this plan?", StringComparison.Ordinal)), "the plan in the sheet", Ct);
        OwnerApp.Keep(app, "plan-review", settled: false);
        (await app.ElementAsync("approval.deny", Ct)).Invoke();
        await GoneAsync(app);
    }

    private static Element Named(IReadOnlyList<Element> shown, string id) => shown.First(element => string.Equals(element.AutomationId, id, StringComparison.Ordinal));

    private static Task<Element> EnabledAsync(DesktopApp app) =>
        app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "approval.approve") is { Enabled: true } enabled ? enabled : null, TimeSpan.FromSeconds(30), "Approve enabled", Ct);

    private static Task<IUIAutomationElement> GoneAsync(DesktopApp app) =>
        app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "approval.dialog") is null ? app.Window : null, TimeSpan.FromSeconds(30), "the sheet gone", Ct);

    /// <summary>Reads the request through as a person scrolls: each step at most nine tenths of the viewport, so no strip is passed over.</summary>
    private static async Task ReadThroughAsync(DesktopApp app)
    {
        var request = (IUIAutomationScrollPattern)(await app.ElementAsync("approval.request", Ct)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        while (request.CurrentVerticallyScrollable != 0 && request.CurrentVerticalScrollPercent < 99.5)
        {
            double view = request.CurrentVerticalViewSize;
            double step = view >= 100 ? 100 : 0.9 * 100 * view / (100 - view);
            double wanted = Math.Min(100, request.CurrentVerticalScrollPercent + step);
            request.SetScrollPercent(-1, wanted);
            _ = await app.Uia.UntilAsync(() => request.CurrentVerticalScrollPercent >= wanted - 0.5 ? app.Window : null, TimeSpan.FromSeconds(30), "the request scrolled to " + wanted + " %", Ct);
        }
    }
}
