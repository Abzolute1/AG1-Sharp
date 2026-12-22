using System.Diagnostics;
using System.Reflection;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Testing;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// One fresh <c>ag1s-desktop.exe</c> for one test (P6.9: each test starts a fresh app instance), built with the solution
/// in this test assembly's configuration, launched with <c>AG1S_DATA_DIR</c> set, and ended when the test is.
/// </summary>
internal sealed class DesktopApp : IAsyncDisposable
{
    private readonly Process _process;
    private readonly HWND _window;
    private readonly string? _linked;

    private DesktopApp(Process process, Uia uia, IUIAutomationElement window, TimeSpan startup, string? linked)
    {
        _process = process;
        _linked = linked;
        Uia = uia;
        Window = window;
        _window = window.CurrentNativeWindowHandle;
        Startup = startup;
    }

    /// <summary>The automation client the test reads and drives the app with.</summary>
    public Uia Uia { get; }

    /// <summary>The app's main window.</summary>
    public IUIAutomationElement Window { get; }

    /// <summary>From <c>Process.Start</c> to the window's <c>Window_WindowOpened</c> event (batch C7).</summary>
    public TimeSpan Startup { get; }

    /// <summary>The same installed path must be used for a second activation of this instance.</summary>
    public string LaunchPath => _process.StartInfo.FileName;

    /// <summary>Whether the app's process has ended.</summary>
    public bool HasExited => _process.HasExited;

    /// <summary>The app's memory now: its working set and its private bytes.</summary>
    public (long WorkingSet, long Private) Memory()
    {
        _process.Refresh();
        return (_process.WorkingSet64, _process.PrivateMemorySize64);
    }

    /// <summary>The built app of this configuration.</summary>
    /// <exception cref="InvalidOperationException">The solution has not been built in this configuration.</exception>
    public static string Executable(bool probes = false)
    {
        string configuration = probes ? "Debug" : typeof(DesktopApp).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";
        string path = RepositoryPaths.Source("Ag1.Desktop", "bin", configuration, "net10.0-windows10.0.26100.0", "win-x64", "ag1s-desktop.exe");
        return File.Exists(path) ? path : throw new InvalidOperationException($"{path} is not built; build Ag1.slnx in {configuration} first.");
    }

    /// <summary>Launches the app on <paramref name="dataDirectory"/> and waits for its window.</summary>
    public static Task<DesktopApp> LaunchAsync(string dataDirectory, CancellationToken cancellationToken) => LaunchAsync(dataDirectory, unseen: true, cancellationToken);

    /// <summary>Launches the app on <paramref name="dataDirectory"/>, unseen or not (C26, C27), and waits for its window.</summary>
    public static Task<DesktopApp> LaunchAsync(string dataDirectory, bool unseen, CancellationToken cancellationToken) =>
        LaunchAsync(dataDirectory, unseen, environment: null, cancellationToken);

    /// <summary>
    /// Launches the app as <see cref="LaunchAsync(string, bool, CancellationToken)"/> does, with <paramref name="environment"/> set as well
    /// (C43). The data directory counts as greeted, so that the start's three points (shown once on a new one) stand in no test's window
    /// but its own; and the side panels stay as the test's preferences say (<c>AG1S_DESKTOP_PANELS=kept</c>), not closed as a fresh open
    /// closes them, unless <paramref name="environment"/> says otherwise.
    /// </summary>
    public static Task<DesktopApp> LaunchAsync(string dataDirectory, bool unseen, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
    {
        Assert.True(Ag1.Desktop.Presentation.Shell.Greeting.Mark(Ag1.Desktop.Presentation.Shell.Greeting.FileIn(dataDirectory)));
        var kept = new Dictionary<string, string>(environment ?? new Dictionary<string, string>(StringComparer.Ordinal), StringComparer.Ordinal);
        kept.TryAdd("AG1S_DESKTOP_PANELS", "kept");
        return LaunchUngreetedAsync(dataDirectory, unseen, kept, cancellationToken);
    }

    /// <summary>
    /// Launches the app on a data directory left as it is, as a person's first open: a new one is greeted, and both side panels start
    /// closed unless <paramref name="environment"/> keeps them.
    /// </summary>
    public static async Task<DesktopApp> LaunchUngreetedAsync(string dataDirectory, bool unseen, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
    {
        // Before anything starts: a game or a presentation in front is never disturbed (OwnersScreen).
        OwnersScreen.MustBeFree();

        // The app talks only to the Host beside it (audit 2026-12-02, P2): with this process's Host serving the data directory, it
        // runs from a linked install whose ag1s-host.exe is this process's image (LinkedInstall).
        // These test-only features are compiled out of the shipping executable. All ordinary UI
        // checks, including keyboard navigation, theme changes and startup, use the Release binary.
        bool probes = environment?.Keys.Any(static key => key is "AG1S_DESKTOP_SCROLL_PROBE" or "AG1S_DESKTOP_STREAM_PROBE" or "AG1S_DESKTOP_PASTE_PROBE"
            or "AG1S_DESKTOP_FOCUS_PROBE" or "AG1S_DESKTOP_BOARD_PROBE" or "AG1S_DESKTOP_SAMPLES"
            or "AG1S_DESKTOP_START_HOUR" or "AG1S_DESKTOP_FIRSTCHANCE" or "AG1S_DESKTOP_MOTION") == true;
        string built = Executable(probes);
        (string? linked, string executable) = DesktopHost.Serves(dataDirectory) ? LinkedInstall.Create(built) : (null, built);
        var uia = new Uia();
        // WinUI and its helpers may hold their current directory past window close.
        // Neither the disposable install nor the disposable data folder can serve as that directory.
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        start.Environment[HostEnvironment.DataDirectoryVariable] = dataDirectory;
        start.Environment.Remove(HostEnvironment.ProviderVariable);
        foreach ((string name, string value) in environment ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            start.Environment[name] = value;
        }

        // The supervised dev runner starts its unseen native pane with Windows'
        // hidden startup state. A focused Preview regression test opts into that
        // same launch state so a screenshot is tested through the real Host
        // protocol, not merely through a visible test window.
        if (environment is not null
            && environment.TryGetValue("AG1S_DESKTOP_TEST_START_HIDDEN", out string? startHidden)
            && string.Equals(startHidden, "1", StringComparison.Ordinal))
        {
            start.WindowStyle = ProcessWindowStyle.Hidden;
        }

        // Unseen by whoever sits at the machine (the owner's request; C26): transparent, click-through and not activated. A
        // test that types still takes the keyboard focus, as it must, through UI Automation's SetFocus.
        if (unseen)
        {
            start.Environment["AG1S_DESKTOP_UNSEEN"] = "1";
        }
        long started = TimeProvider.System.GetTimestamp();
        Process process = Process.Start(start) ?? throw new InvalidOperationException("ag1s-desktop.exe did not start.");
        try
        {
            IUIAutomationElement window = await uia.UntilAsync(() => WindowOf(uia, process.Id), TimeSpan.FromSeconds(30), "the desktop's window", cancellationToken);
            TimeSpan startup = TimeProvider.System.GetElapsedTime(started);
            uia.Watch(window);
            var app = new DesktopApp(process, uia, window, startup, linked);
#if !DEBUG
            // A normal launch closes the side panels. Use the same control as a user to open
            // the session list. Startup above still measures only the first window event.
            if (!probes && string.Equals(environment?.GetValueOrDefault("AG1S_DESKTOP_PANELS"), "kept", StringComparison.Ordinal))
            {
                (await app.ElementAsync("shell.toggle-sidebar", cancellationToken)).Invoke();
                await app.ElementAsync("sidebar.settings", cancellationToken);
            }
#endif
            return app;
        }
        catch
        {
            uia.Dispose();
            using (process)
            {
                _ = End(process);
            }
            if (linked is not null)
            {
                Ag1.Testing.Manifest.TestManifest.DeleteFolder(linked);
            }

            throw;
        }
    }

    /// <summary>The visible element with <paramref name="automationId"/>, once an event shows it.</summary>
    public Task<Element> ElementAsync(string automationId, CancellationToken cancellationToken) =>
        string.Equals(automationId, SettingsSection.Gallery.AutomationId, StringComparison.Ordinal)
            || SettingsSection.Areas.Any(page => string.Equals(page.AutomationId, automationId, StringComparison.Ordinal))
            ? SettingsScroll.PageAsync(this, automationId, cancellationToken)
            : Uia.UntilAsync(() => Element.Find(Uia, Window, automationId), TimeSpan.FromSeconds(30), "'" + automationId + "'", cancellationToken);

    /// <summary>
    /// A selection can update the page while the flyout is still closing. Wait for the previous item to
    /// leave the tree before opening, then resolve the enabled item from the new menu. Invoke only once.
    /// </summary>
    public async Task<Element> OpenMenuAsync(string buttonId, string itemId, CancellationToken cancellationToken)
    {
        Element button = await Uia.UntilAsync(() => Element.Find(Uia, Window, itemId) is null
            && Element.Find(Uia, Window, buttonId) is { Enabled: true } ready ? ready : null,
            TimeSpan.FromSeconds(30), $"'{buttonId}' ready with its menu closed", cancellationToken);
        button.Invoke();
        return await Uia.UntilAsync(() => Element.Find(Uia, Window, itemId) is { Enabled: true } item ? item : null,
            TimeSpan.FromSeconds(30), $"'{itemId}' enabled after opening '{buttonId}'", cancellationToken);
    }

    /// <summary>Waits until <paramref name="holds"/> is true of the window's visible elements.</summary>
    public Task<IReadOnlyList<Element>> UntilAsync(Func<IReadOnlyList<Element>, bool> holds, string what, CancellationToken cancellationToken) =>
        Uia.UntilAsync(() => Element.Visible(Uia, Window) is { } visible && holds(visible) ? visible : null, TimeSpan.FromSeconds(30), what, cancellationToken);

    // Use the same close command as the title bar on the exact window
    // observed at launch. An owned menu or temporary top-level surface may
    // be around during teardown. It must never receive the close instead.
    private unsafe bool OwnsWindow()
    {
        uint owner = 0;
        return !_process.HasExited && !_window.IsNull && UiNative.GetWindowThreadProcessId(_window, &owner) != 0 && owner == (uint)_process.Id;
    }

    private bool RequestClose(bool direct = false)
    {
        const uint systemCommand = 0x0112;
        const uint windowClose = 0x0010;
        const nuint close = 0xF060;
        return OwnsWindow() && (direct
            ? UiNative.PostMessage(_window, windowClose, default, default)
            : UiNative.PostMessage(_window, systemCommand, new WPARAM(close), default));
    }

    public async ValueTask DisposeAsync()
    {
        Uia.Dispose();
        bool posted = RequestClose();
        bool direct = false;
        bool stillOpen = false;
        bool forced = false;
        int id = _process.Id;
        using (_process)
        {
            if (!await Task.Run(() => _process.WaitForExit(10_000), CancellationToken.None))
            {
                // The app can still be draining a large stream or a window
                // command can be deferred. Give the original window one
                // direct WM_CLOSE, only after rechecking its process. If it
                // has already closed, allow time for the process to drain.
                direct = RequestClose(direct: true);
                if (!await Task.Run(() => _process.WaitForExit(20_000), CancellationToken.None))
                {
                    stillOpen = OwnsWindow();
                    forced = await Task.Run(() => End(_process), CancellationToken.None);
                }
            }
        }

        if (_linked is not null)
        {
            Ag1.Testing.Manifest.TestManifest.DeleteFolder(_linked);
        }

        if (forced)
        {
            throw new TimeoutException($"Desktop process {id} required forced cleanup. Caption close posted {posted}, direct close posted {direct}, original window still open {stillOpen}.");
        }
    }

    /// <summary>
    /// The top-level window of <paramref name="processId"/>, or null. UI Automation matches the process itself, so no other
    /// program's window is read: one that closed while it was read failed three launches of the gate at 3024dc0 (E_UNEXPECTED
    /// and "element not available" from another process's window, with the owner's programs open).
    /// </summary>
    private static IUIAutomationElement? WindowOf(Uia uia, int processId) =>
        uia.Root.FindFirst(TreeScope.TreeScope_Children, uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ProcessIdPropertyId, processId));

    private static bool End(Process process)
    {
        bool alreadyExited = process.HasExited;
        if (!alreadyExited)
        {
            process.Kill(entireProcessTree: true);
        }

        // Windows can publish the exit code while the final thread still holds the
        // linked files. Give only an already exited app the longer drain interval.
        int releaseMs = alreadyExited ? 120_000 : 45_000;
        if (!process.WaitForExit(releaseMs))
        {
            throw new TimeoutException($"Desktop process {process.Id} did not release its resources after {releaseMs} ms (already exited: {alreadyExited}).");
        }

        return !alreadyExited;
    }
}
