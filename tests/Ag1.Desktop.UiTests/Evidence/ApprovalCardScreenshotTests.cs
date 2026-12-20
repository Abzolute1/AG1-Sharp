using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Pictures of the approval card (the owner's decisions of 2026-12-13), against a scripted Host under "Approval cards: Small": a long
/// command outside the sandbox in a session that read seven websites (the small card with the amber sign), a write about the owner and a
/// change to a protected file (without it); each small, as every card opens, then opened; in the dark and the light theme, at 100% and
/// 150%; and the Access page's "Approval cards" row. On the way it checks what a picture cannot: each card opens small with its line of
/// facts, the sign is there exactly when the session read outside content, and opened, the command is named whole with the rights and
/// warning lines and the digest. Written to the folder <c>AG1_APPROVAL_OUT</c> names, and skipped without it. The requests are test data.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class ApprovalCardScreenshotTests
{
    private const string OutVariable = "AG1_APPROVAL_OUT";

    private const string LongCommand = "npm install --save-dev vitest@3.2.4 @vitest/coverage-v8@3.2.4 happy-dom@18.0.1 @testing-library/dom@10.4.0 "
        + "@testing-library/user-event@14.6.1 msw@2.10.2 && npx vitest run --coverage --reporter=verbose --pool=forks --poolOptions.forks.singleFork "
        + "--coverage.include=src/**/*.ts --coverage.exclude=src/**/*.d.ts --coverage.reporter=text --coverage.reporter=lcov --coverage.thresholds.lines=80";

    private static readonly string[] Sites = ["vitest.dev", "github.com", "www.npmjs.com", "stackoverflow.com", "dev.to", "medium.com", "mswjs.io"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, int> Cases => new()
    {
        { nameof(ThemeChoice.Graphite), 100 },
        { nameof(ThemeChoice.Graphite), 150 },
        { nameof(ThemeChoice.Light), 100 },
        { nameof(ThemeChoice.Light), 150 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_card_drawn_small_and_opened_for_the_owners_review(string theme, int scale)
    {
        string? output = Environment.GetEnvironmentVariable(OutVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(output), $"Set {OutVariable} to the folder the pictures go to.");
        string tone = string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scene.Serve);
        string file = DisplayPreferences.FileIn(host.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, $"window=20,20,1800,1125,False\ntheme={theme}\nui.scale={scale}\n", Ct);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
        await app.ElementAsync("composer.input", Ct);
        Directory.CreateDirectory(output!);

        DateTimeOffset now = TimeProvider.System.GetUtcNow();
        foreach ((string name, ApprovalRequestedBody request, string title, string line) in Questions(scene.Tidy, now))
        {
            await host.SendAsync(UiMethods.ApprovalRequested, request);
            IReadOnlyList<Element> small = await app.UntilAsync(visible => visible.Any(element => string.Equals(element.AutomationId, "approval.line", StringComparison.Ordinal) && string.Equals(element.Name, line, StringComparison.Ordinal)), "the small card " + name, Ct);
            Element details = await app.ElementAsync("approval.details", Ct);
            Assert.False(details.IsExpanded);
            Assert.DoesNotContain(small, static element => element.AutomationId is "approval.heading" or "approval.digest" or "approval.sentence");
            bool tainted = request.Tainted;
            Assert.Equal(tainted, small.Any(static element => string.Equals(element.AutomationId, "approval.sign", StringComparison.Ordinal) && element.Name.StartsWith("This session read 7 websites.", StringComparison.Ordinal)));
            Keep(app, output!, $"approval-{name}-small-{tone}-{scale}");
            details.Expand();
            IReadOnlyList<Element> opened = await app.UntilAsync(visible => visible.Any(element => string.Equals(element.AutomationId, "approval.heading", StringComparison.Ordinal) && string.Equals(element.Name, title, StringComparison.Ordinal)), "the opened card " + name, Ct);
            if (tainted)
            {
                Assert.Contains(opened, static element => string.Equals(element.Name, "Command: " + LongCommand, StringComparison.Ordinal));
                Assert.Contains(opened, static element => string.Equals(element.AutomationId, "approval.outside-containment", StringComparison.Ordinal));
                Assert.Contains(opened, static element => string.Equals(element.AutomationId, "approval.taint", StringComparison.Ordinal));
            }

            // At 150% Details reaches below the card's viewer: it is scrolled to its end as a person would, so the digest is in view.
            var scroll = (IUIAutomationScrollPattern)(await app.ElementAsync("approval.request", Ct)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
            await app.Uia.UntilAsync(() => scroll.CurrentVerticallyScrollable == 0 || scroll.CurrentVerticalScrollPercent >= 99.5 ? app.Window : Scrolled(scroll), TimeSpan.FromSeconds(30), "Details scrolled to its end", Ct);
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "approval.digest", StringComparison.Ordinal)), "Details " + name, Ct);
            Keep(app, output!, $"approval-{name}-opened-{tone}-{scale}");
            await host.SendAsync(UiMethods.ApprovalClosed, new ApprovalClosedBody(request.ApprovalId, "cancelled"));
            await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "approval.dialog") is null ? app.Window : null, TimeSpan.FromSeconds(30), "the card gone", Ct);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_approval_cards_row_on_the_access_page(string theme, int scale)
    {
        string? output = Environment.GetEnvironmentVariable(OutVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(output), $"Set {OutVariable} to the folder the pictures go to.");
        string tone = string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, read => read.SessionId is { } session ? new SessionSettingsBody(4, 4, session, Running: 1) : new SessionSettingsBody(4, 4));
        });
        string file = DisplayPreferences.FileIn(host.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, $"window=20,20,1800,1125,False\ntheme={theme}\nui.scale={scale}\n", Ct);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.section.access", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "settings.approval-cards", Ct, whole: true);
        await SettingsScroll.RevealAsync(app, "settings.approval-cards.full", Ct);
        Assert.NotNull(Element.Find(app.Uia, app.Window, "settings.approval-cards.small"));
        Assert.NotNull(Element.Find(app.Uia, app.Window, "settings.approval-cards.full"));
        Directory.CreateDirectory(output!);
        Keep(app, output!, $"approval-cards-setting-{tone}-{scale}");
    }

    private static IEnumerable<(string Name, ApprovalRequestedBody Request, string Title, string Line)> Questions(SessionId session, DateTimeOffset now)
    {
        var ids = new UuidV7IdSource(TimeProvider.System);
        ApprovalRequestedBody Ask(string tool, ToolEffect effect, ContainmentTier tier, AskReason[] reasons, ApprovalFieldBody[] fields) => new(
            ApprovalId.New(ids), Ag1.Domain.Primitives.Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes(tool + fields[0].Value)), tool, effect, fields, reasons, now.AddMinutes(10), Tainted: false, SessionId: session, Tier: tier, Small: true);

        yield return ("outside-sandbox", Ask("shell", ToolEffect.Execute, ContainmentTier.HostControl, [AskReason.FullRights],
        [
            new("Runs as", "You, outside the sandbox: it can read and change anything your account can, and reach the network."),
            new("Why", "The sandbox stopped it: it needs the network, which the sandbox does not have (a restore, an install, a fetch or push)."),
            new("Command", LongCommand),
            new("Shell", "powershell"),
            new("Interpreter", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe (sha256 9785001b0dcf755eddb8af294a373c0b87b2498660f724e76c4d53f9c217c7a3)", Detail: true),
            new("Command line", "powershell.exe -NoLogo -NoProfile -NonInteractive -Command " + LongCommand, Detail: true),
            new("Working directory", "(workspace root)"),
            new("Time limit", "120000 ms"),
        ]) with
        { Tainted = true, TaintSources = [.. Sites.Select(static site => "web:https://" + site)] }, "Run this outside the sandbox?", "Run a command outside the sandbox");

        yield return ("about-you", Ask("memory", ToolEffect.StateOnly, ContainmentTier.ReadOnly, [AskReason.UserDurableState],
        [
            new("Kept about you and given to the model in every session", "Never push to a remote unless I ask for it in that message."),
            new("op", "add"),
            new("scope", "user"),
        ]), "Remember this about you?", "Remember something about you");

        yield return ("protected-file", Ask("write", ToolEffect.WriteWorkspace, ContainmentTier.Write, [AskReason.ProtectedPath],
        [
            new("Path", ".git/hooks/pre-commit"),
            new("Expected state", "absent"),
            new("Diff", "--- /dev/null\n+++ b/.git/hooks/pre-commit\n@@ -0,0 +1,3 @@\n+#!/bin/sh\n+dotnet format --verify-no-changes\n+dotnet build -warnaserror\n"),
        ]), "Change a protected file?", "Change the protected file .git/hooks/pre-commit");
    }

    private static IUIAutomationElement? Scrolled(IUIAutomationScrollPattern scroll)
    {
        scroll.SetScrollPercent(-1, 100);
        return null;
    }

    private static void Keep(DesktopApp app, string directory, string name)
    {
        WindowCapture capture;
        try
        {
            capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        }
        catch (TimeoutException)
        {
            // The open session's turn keeps its working line moving: the window is taken as it is.
            capture = WindowCapture.Of(app.Window.CurrentNativeWindowHandle);
        }

        capture.Save(Path.Combine(directory, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
