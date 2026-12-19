using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// The owner's view, captured without a window anyone sees (v11, stage D). The Host's own rule makes an unseen window an
/// <c>automation</c> client (C27), whose owner-only menus are off; here the app runs against its own isolated Host whose verifier gives
/// every client the role it asks for (<see cref="FixedVerifier"/>), so the unseen app is the owner it asks to be, exactly as it is for a
/// person on the installed Host. Nothing else differs: the app, its pipe and the Host are the real ones. The rule itself stays tested in
/// <c>DesktopOwnerTests</c> and the Host's role tests.
/// </summary>
internal static class OwnerApp
{
    /// <summary>Where the stage's captures are kept.</summary>
    public static string Captures => Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "v11-stage-d");

    /// <summary>A Host whose clients, the unseen app among them, have the role they ask for.</summary>
    public static Task<DesktopHost> HostAsync(CancellationToken cancellationToken) => DesktopHost.StartAsync(new FixedVerifier(), cancellationToken);

    /// <summary>Connect as the owner. Only keyboard checks on a disposable VM need a foreground window.</summary>
    public static async Task<DesktopApp> LaunchAsync(DesktopHost host, CancellationToken cancellationToken, bool keyboard = false)
    {
        DesktopApp app = keyboard
            ? await Keyboard.LaunchAsync(host.Options.DataDirectory, cancellationToken)
            : await DesktopApp.LaunchAsync(host.Options.DataDirectory, cancellationToken);
        try
        {
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", owner", StringComparison.Ordinal)), "the owner role", cancellationToken);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    /// <summary>A session in the workspace <paramref name="workspace"/> whose one turn, <paramref name="prompt"/>, has ended.</summary>
    public static async Task<string> IdleAsync(DesktopHost host, string workspace, string prompt)
    {
        string session = await host.CreateSessionInAsync(workspace, DesktopHost.Script(ModelScript.Say("Done.")));
        await host.PromptAsync(session, prompt);
        return session;
    }

    /// <summary>Selects <paramref name="session"/> and waits for its conversation.</summary>
    public static async Task OpenAsync(DesktopApp app, string session, CancellationToken cancellationToken)
    {
        (await app.ElementAsync("sidebar.session." + session, cancellationToken)).Select();
        await app.ElementAsync("composer.input", cancellationToken);
    }

    /// <summary>Sends <paramref name="prompt"/> from the composer through UI Automation's Value and Invoke patterns: no key is pressed.</summary>
    public static async Task SendAsync(DesktopApp app, string prompt, CancellationToken cancellationToken)
    {
        (await app.ElementAsync("composer.input", cancellationToken)).SetValue(prompt);
        (await app.ElementAsync("composer.send", cancellationToken)).Invoke();
    }

    /// <summary>Captures the window once it has stood still, into <see cref="Captures"/>.</summary>
    public static WindowCapture Keep(DesktopApp app, string name, bool settled = true)
    {
        // When a page opens a field, allow the text caret to blink between captures.
        WindowCapture capture;
        try
        {
            capture = settled ? WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(250)) : WindowCapture.Of(app.Window.CurrentNativeWindowHandle);
        }
        catch (TimeoutException timeout)
        {
            // Keep a diagnostic pair for a failing stability check. A moving frame never passes as a capture.
            Directory.CreateDirectory(Captures);
            var handle = app.Window.CurrentNativeWindowHandle;
            WindowCapture first = WindowCapture.Of(handle);
            first.Save(Path.Combine(Captures, name + "-moving-a.png"));
            WindowCapture.Of(handle).Save(Path.Combine(Captures, name + "-moving-b.png"));
            throw new TimeoutException($"The {name} view did not settle.", timeout);
        }

        Directory.CreateDirectory(Captures);
        capture.Save(Path.Combine(Captures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
        return capture;
    }
}
