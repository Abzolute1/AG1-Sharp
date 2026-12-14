using System.Diagnostics;
using System.Reflection;
using Ag1.Desktop.UiTests.Support;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Setup.UiTests.Support;

/// <summary>
/// One run of the built <c>ag1s-setup.exe</c> in a sandbox, unseen (transparent, click-through, the foreground handed back), read and
/// driven through UI Automation only, and ended with the test. Its pictures come from the window's own surface (<c>PrintWindow</c>),
/// taken under the machine-wide <c>AG1-UiRig</c> mutex that every executor's rig shares tonight.
/// </summary>
internal sealed class SetupProcess : IAsyncDisposable
{
    private readonly Process _process;

    private SetupProcess(Process process, Uia uia, IUIAutomationElement window)
    {
        _process = process;
        Uia = uia;
        Window = window;
    }

    public Uia Uia { get; }

    public IUIAutomationElement Window { get; }

    /// <summary>The built program of this configuration.</summary>
    public static string Executable()
    {
        string configuration = typeof(SetupProcess).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";
        string path = Path.Combine(RigSandbox.RepositoryRoot, "src", "Ag1.Installer", "bin", configuration, "net10.0-windows10.0.26100.0", "win-x64", "ag1s-setup.exe");
        return File.Exists(path) ? path : throw new InvalidOperationException($"{path} is not built; build src/Ag1.Installer in {configuration} first.");
    }

    /// <summary>Starts the program on <paramref name="sandbox"/> with the rig's <paramref name="settings"/>, and waits for its window's heading.</summary>
    public static async Task<SetupProcess> LaunchAsync(RigSandbox sandbox, IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken)
    {
        var uia = new Uia();
        var start = new ProcessStartInfo(Executable()) { UseShellExecute = false };
        // Only the command line makes a sandbox: a double-clicked setup never runs in one.
        start.ArgumentList.Add("--sandbox");
        start.ArgumentList.Add(sandbox.Root);
        foreach ((string name, string value) in settings)
        {
            start.ArgumentList.Add("--sandbox-" + name.ToLowerInvariant());
            start.ArgumentList.Add(value);
        }

        Process process = Process.Start(start) ?? throw new InvalidOperationException("ag1s-setup.exe did not start.");
        try
        {
            IUIAutomationElement window = await uia.UntilAsync(() => uia.Root.FindFirst(TreeScope.TreeScope_Children, uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ProcessIdPropertyId, process.Id)), TimeSpan.FromSeconds(30), "the setup window", cancellationToken);
            uia.Watch(window);
            var run = new SetupProcess(process, uia, window);
            _ = await run.ElementAsync("setup.heading", cancellationToken);
            return run;
        }
        catch
        {
            End(process);
            uia.Dispose();
            throw;
        }
    }

    /// <summary>The visible element with <paramref name="automationId"/>.</summary>
    public Task<Element> ElementAsync(string automationId, CancellationToken cancellationToken) =>
        Uia.UntilAsync(() => Element.Find(Uia, Window, automationId), TimeSpan.FromSeconds(30), "'" + automationId + "'", cancellationToken);

    /// <summary>Waits until the element <paramref name="automationId"/> is shown with a name <paramref name="holds"/> accepts.</summary>
    public Task<Element> NamedAsync(string automationId, Func<string, bool> holds, CancellationToken cancellationToken) =>
        Uia.UntilAsync(() => Element.Find(Uia, Window, automationId) is { } found && holds(found.Name) ? found : null, TimeSpan.FromSeconds(30), "'" + automationId + "' as expected", cancellationToken);

    /// <summary>Waits for the page whose heading is <paramref name="heading"/>.</summary>
    public Task<Element> PageAsync(string heading, CancellationToken cancellationToken) =>
        NamedAsync("setup.heading", name => string.Equals(name, heading, StringComparison.Ordinal), cancellationToken);

    /// <summary>Every visible element now.</summary>
    public IReadOnlyList<Element> Visible() => Element.Visible(Uia, Window);

    /// <summary>Captures the window once it has stood still, into <paramref name="path"/>, under the rig's mutex.</summary>
    public WindowCapture Keep(string path)
    {
        using var rig = new Mutex(initiallyOwned: false, "AG1-UiRig");
        bool owned;
        try
        {
            owned = rig.WaitOne(TimeSpan.FromMinutes(2));
        }
        catch (AbandonedMutexException)
        {
            owned = true;
        }

        try
        {
            WindowCapture capture = WindowCapture.Settled(Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            capture.Save(path);
            Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
            return capture;
        }
        finally
        {
            if (owned)
            {
                rig.ReleaseMutex();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        Uia.Dispose();
        _process.CloseMainWindow();
        using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await _process.WaitForExitAsync(bound.Token);
        }
        catch (OperationCanceledException)
        {
            End(_process);
        }

        _process.Dispose();
    }

    private static void End(Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(10_000);
        }
    }
}
