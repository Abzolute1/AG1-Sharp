using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;

namespace Ag1.Desktop;

/// <summary>
/// The app's one path for an error that nothing else handled (D17): it is written to <c>desktop\errors.log</c> under the data
/// directory, and the window stays open wherever Windows lets it. Work an event handler starts goes through <see cref="Run"/>,
/// the clipboard through <see cref="Copy"/> and the default browser through <see cref="OpenAsync"/>, so that none of them can
/// end the app: a failure is recorded and the handler returns.
/// </summary>
internal static class Faults
{
    /// <summary>The log is cut back to its newest half once it passes this size.</summary>
    private const long MaxLogBytes = 256 * 1024;

    private static readonly Lock Writing = new();
    private static string? _log;

    /// <summary>The log's path once <see cref="Watch"/> ran; null before.</summary>
    public static string? Log => _log;

    /// <summary>Watches <paramref name="app"/>, the process and the task scheduler for unhandled errors.</summary>
    public static void Watch(Application app, string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(app);
        _log = Path.Combine(dataDirectory, "desktop", "errors.log");

        // On the UI thread: recorded, and handled so that the window stays, unless the process cannot go on.
        app.UnhandledException += (_, args) =>
        {
            Record(args.Exception, "window");
            args.Handled = !IsFatal(args.Exception);
        };

        // Another thread's error ends the process whatever is done; it is recorded first.
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Record(args.ExceptionObject as Exception, "process");

        // A task nobody awaited: recorded, and observed.
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Record(args.Exception, "task");
            args.SetObserved();
        };
#if DEBUG
        WatchAsThrown(app.DebugSettings);
#endif
    }

#if DEBUG
    [ThreadStatic]
    private static bool _recording;

    /// <summary>
    /// When a debug build is asked for its errors as they are thrown (AG1S_DESKTOP_FIRSTCHANCE=1, the UI rig's): every managed exception where it
    /// was thrown, and XAML's binding and resource failures, into the log, so a crash Windows reports only as a stowed exception has its
    /// cause written down.
    /// </summary>
    private static void WatchAsThrown(DebugSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!string.Equals(Environment.GetEnvironmentVariable("AG1S_DESKTOP_FIRSTCHANCE"), "1", StringComparison.Ordinal))
        {
            return;
        }

        AppDomain.CurrentDomain.FirstChanceException += (_, args) =>
        {
            if (_recording)
            {
                return;
            }

            _recording = true;
            Record(new InvalidOperationException("thrown at " + Environment.StackTrace, args.Exception), "first chance");
            _recording = false;
        };
        settings.BindingFailed += (_, args) => Record(new InvalidOperationException(args.Message), "binding");
        settings.XamlResourceReferenceFailed += (_, args) => Record(new InvalidOperationException(args.Message), "resource");
    }
#endif

    /// <summary>Starts <paramref name="work"/> from an event handler; a failure is recorded, never thrown into the dispatcher.</summary>
    public static void Run(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        // A synchronous throw reaches the window's handler above, which records it and keeps the window.
        _ = work().ContinueWith(static failed => Record(failed.Exception, "handler"), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    /// <summary>Puts <paramref name="text"/> on the clipboard; false when Windows refused it (another app holding the clipboard).</summary>
    public static bool Copy(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text ?? string.Empty);
            Clipboard.SetContent(package);
            return true;
        }
        catch (Exception refused) when (refused is COMException or UnauthorizedAccessException)
        {
            Record(refused, "clipboard");
            return false;
        }
    }

    /// <summary>Opens <paramref name="address"/> in the default browser; false when Windows did not.</summary>
    public static async Task<bool> OpenAsync(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        try
        {
            return await Windows.System.Launcher.LaunchUriAsync(address);
        }
        catch (Exception refused) when (refused is COMException or UnauthorizedAccessException or ArgumentException)
        {
            Record(refused, "launcher");
            return false;
        }
    }

    /// <summary>Appends <paramref name="error"/> to the log, with when and where; a log that cannot be written is left alone.</summary>
    public static void Record(Exception? error, string where)
    {
        if (error is null || _log is not { } log)
        {
            return;
        }

        string entry = string.Create(CultureInfo.InvariantCulture, $"{TimeProvider.System.GetUtcNow():O} {where}: {error}\n\n");
        lock (Writing)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(log)!);
                if (File.Exists(log) && new FileInfo(log).Length > MaxLogBytes)
                {
                    string kept = File.ReadAllText(log);
                    File.WriteAllText(log, kept[(kept.Length / 2)..]);
                }

                File.AppendAllText(log, entry);
            }
            catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
            {
                // The error stays unrecorded; the app goes on.
            }
        }
    }

    /// <summary>An error after which the process cannot be trusted to go on.</summary>
    private static bool IsFatal(Exception error) => error is OutOfMemoryException or StackOverflowException or AccessViolationException or SEHException;
}
