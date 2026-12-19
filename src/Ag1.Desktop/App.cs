using Ag1.Contracts.Ipc;
using Ag1.Desktop.Hosting;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;

namespace Ag1.Desktop;

/// <summary>
/// The desktop app (P6; plan revision 70). It is defined in code, not in XAML, so that it stays internal (§10.2 allows no
/// CA1515 suppression in <c>src/</c>, and the XAML compiler declares a XAML-defined application public): it merges the
/// same resource dictionaries an <c>App.xaml</c> would, and answers type lookups with the provider the XAML compiler
/// generates for this assembly, which knows the app's own controls and the WinUI controls behind them (v11: before, only
/// the WinUI controls were known, so no user control could be used in markup). It finds the current user's Host exactly
/// as the CLI does, with <c>AG1S_DATA_DIR</c> honoured, and starts the installed Host beside it only when none serves the
/// pipe.
/// </summary>
internal sealed class App : Application, IXamlMetadataProvider
{
    /// <summary>
    /// The provider the XAML compiler writes for this assembly in its second pass, which knows the app's own types and, behind
    /// them, the WinUI controls'. The XAML compiler's first pass compiles this file before that provider exists, to learn the
    /// app's types; the project defines <c>AG1_XAML_PROVIDER</c> only for the real compile after it (Ag1.Desktop.csproj).
    /// </summary>
#if AG1_XAML_PROVIDER
    private readonly Ag1_Desktop_XamlTypeInfo.XamlMetaDataProvider _types = new();
#else
    private readonly Microsoft.UI.Xaml.XamlTypeInfo.XamlControlsXamlMetaDataProvider _types = new();
#endif
    private Window? _window;

    public App()
    {
        FocusVisualKind = FocusVisualKind.HighVisibility;
    }

    public IXamlType GetXamlType(Type type) => _types.GetXamlType(type);

    public IXamlType GetXamlType(string fullName) => _types.GetXamlType(fullName);

    public XmlnsDefinition[] GetXmlnsDefinitions() => _types.GetXmlnsDefinitions();

    /// <summary>Launches; a launch that failed before its window was made is recorded and the process ends, rather than lingering unseen.</summary>
    protected override void OnLaunched(LaunchActivatedEventArgs args) =>
        _ = LaunchAsync().ContinueWith(
            failed =>
            {
                Faults.Record(failed.Exception, "launch");
                if (_window is null)
                {
                    Exit();
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.FromCurrentSynchronizationContext());

    private async Task LaunchAsync()
    {
        string? dataVariable = Environment.GetEnvironmentVariable(HostEnvironment.DataDirectoryVariable);
        string dataDirectory = SingleInstance.DataDirectory();
        Faults.Watch(this, dataDirectory);

        // The resources an App.xaml would merge, parsed together; a code-defined application adds them once running.
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("ms-appx:///Themes/Application.xaml") });

        // The session view's own additions (2026-12-03), after the theme's dictionaries so that they can build on its keys.
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("ms-appx:///Themes/SessionAdditions.xaml") });

        // How the owner set the window to look (Settings → Appearance): its fonts and density into the theme's styles before any view is
        // made, so the first frame already has them.
        DisplayPreferences preferences = DisplayPreferences.Load(DisplayPreferences.FileIn(dataDirectory));
        OpenFresh(preferences);
        Theming.AppearanceStart.Apply(Resources, preferences.Appearance, Theming.AppearanceStart.InstalledFonts());

        // The language dates, times and numbers are written in (Settings → General), when the owner chose one over Windows' own.
        if (Ag1.Desktop.Presentation.Design.Cultures.Of(preferences.Culture) is { } culture)
        {
            (System.Globalization.CultureInfo.DefaultThreadCurrentCulture, System.Globalization.CultureInfo.CurrentCulture) = (culture, culture);
        }
#if DEBUG
        // A debug build's gallery (AG1S_DESKTOP_SAMPLES=1): Settings shows every control in every state as a last area, and its
        // Host-backed pages read scripted data, so each state is seen without a key, a model file or a download.
        bool samples = string.Equals(Environment.GetEnvironmentVariable("AG1S_DESKTOP_SAMPLES"), "1", StringComparison.Ordinal);
        Ag1.Desktop.Presentation.Pages.SettingsSection.GalleryShown = samples;
        Ag1.Desktop.Presentation.Pages.SettingsHost.UseSamples = samples;
#endif

        var connector = PipeHostConnector.ForCurrentUser(dataVariable, new InstalledHostLauncher());
        var ui = new DispatcherQueueUi(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
        var window = new MainWindow(connector, ui, typeof(App).Assembly.GetName().Version?.ToString() ?? "0", preferences);
        _window = window;

        // The local model server starts from the settings of Models → Local models, on each connection's Host (owner's decision of
        // 2026-12-03); a server that already answers is only attached to.
        window.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(window.Shell.Settings), StringComparison.Ordinal) && window.Shell.Settings is { } settings)
            {
                Hosting.LocalModelServer.Plans = cancellationToken => Ag1.Desktop.Presentation.Pages.LocalLaunchPlans.FromHostAsync(settings.Calls, preferences, cancellationToken);
            }
        };
        MotionCount.Attach(window);
        if (UnseenWindow.Requested(dataVariable, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)))
        {
            UnseenWindow.Show(window);
#if DEBUG
            window.StartScrollProbe(dataDirectory);
#endif
        }
        else
        {
            if (preferences.HideFromCapture)
            {
                preferences.CaptureUnavailable = !CaptureExclusion.Apply(window);
            }

            window.Activate();

            // Toasts and the tray are for a person: an unseen window has nobody to tell (C37).
            ShellIntegration.Start(window, preferences);
        }

        // The owner role asks for a window a person can see (plan revision 82, C27), and a window before its first frame may
        // still be cloaked: the connection waits for it.
        await ShowFirstFrameAsync(window, preferences).ConfigureAwait(true);

        await window.Shell.ConnectAsync(startHost: true, CancellationToken.None).ConfigureAwait(true);

        // The first screen: the two ways to get a model when there is none, else straight into a chat when there is no session yet.
        await window.FirstRunAsync().ConfigureAwait(true);

        // What this launch, and every one handed on, asks to open (C38).
        Launches.Start(window);

        // The local model in use is started with the app when its server is not running (plan revision 139).
        await window.EnsureLocalModelAsync().ConfigureAwait(true);
    }

    private static async Task ShowFirstFrameAsync(Window window, DisplayPreferences preferences)
    {
        await FirstFrameAsync().ConfigureAwait(true);
        if (preferences.CaptureUnavailable)
        {
            var warning = new Microsoft.UI.Xaml.Controls.ContentDialog
            {
                XamlRoot = window.Content.XamlRoot,
                Title = "Screenshot protection is off",
                Content = "Windows could not exclude AG1 Sharp from screen captures. This window may appear in screenshots and recordings. You can retry in Settings, Appearance.",
                CloseButtonText = "Continue",
            };
            _ = await warning.ShowAsync();
        }
    }

    /// <summary>Completes once the window's content has been drawn: on the second frame, so that the first was presented.</summary>
    private static Task FirstFrameAsync()
    {
        var drawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int frames = 0;
        EventHandler<object>? counted = null;
        counted = (_, _) =>
        {
            if (++frames == 2)
            {
                Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= counted;
                drawn.TrySetResult();
            }
        };
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += counted;
        return drawn.Task;
    }

    /// <summary>
    /// A fresh open shows the start alone: both side panels closed, their widths kept (2026-12-12). A debug build run by the UI tests keeps
    /// them as the test's preferences say (<c>AG1S_DESKTOP_PANELS=kept</c>), as those tests were written against an open sidebar.
    /// </summary>
    private static void OpenFresh(DisplayPreferences preferences)
    {
#if DEBUG
        if (string.Equals(Environment.GetEnvironmentVariable("AG1S_DESKTOP_PANELS"), "kept", StringComparison.Ordinal))
        {
            return;
        }
#endif
        FreshOpen.Apply(preferences);
    }
}
