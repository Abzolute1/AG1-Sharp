using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Ag1.Installer;

/// <summary>The entry point: WinRT's COM wrappers, then the setup application on this thread with its dispatcher's context.</summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(static _ => Begin());
    }

    private static void Begin()
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
        _ = new SetupApp();
    }
}
