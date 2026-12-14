using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Ag1.Desktop;

/// <summary>The entry point: WinRT's COM wrappers, then the application on this thread with its dispatcher's context.</summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();

        // What ag1s setup asks of the installed desktop (H2): done before any window, and then the process ends.
        if (SetupFlags.TryRun(Environment.GetCommandLineArgs()[1..], out int setup))
        {
            Environment.ExitCode = setup;
            return;
        }

        // One name for the app's windows, toasts and taskbar button, before the first window (C37).
        // A refusal leaves Windows' own grouping, which changes nothing the app does.
        _ = Windows.Win32.PInvoke.SetCurrentProcessExplicitAppUserModelID(ShellIntegration.AppUserModelId);

        // One running app per data directory (C38): a second hands its launch to the first and ends.
        if (SingleInstance.First() is { } first)
        {
            // Handed on from another thread, as the STA's own must not wait on it.
            Task.Run(() => SingleInstance.HandOnAsync(first)).GetAwaiter().GetResult();
            return;
        }

        Application.Start(static _ => Begin());
    }

    private static void Begin()
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
        _ = new App();
    }
}
