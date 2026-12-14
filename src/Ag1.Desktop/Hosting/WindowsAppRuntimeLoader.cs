using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ag1.Desktop.Hosting;

/// <summary>
/// What the Windows App SDK's own auto-initializer does for a self-contained app, done here instead (plan revision 70,
/// batch C10). That initializer declares its P/Invoke without a DLL search path, which the analyzers refuse (CA5392), and
/// §10.2 allows no suppression for it. This one is the same three steps: name the app's directory as the runtime's base,
/// stamp it with this process's id so no child process inherits it, and load <c>Microsoft.WindowsAppRuntime.dll</c> by
/// its full path in the app's directory, so no search path is consulted at all.
/// </summary>
internal static class WindowsAppRuntimeLoader
{
    private const string Runtime = "Microsoft.WindowsAppRuntime.dll";

    [ModuleInitializer]
    internal static unsafe void Load()
    {
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY_PID", Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

        // Loaded for the life of the process, as an import table entry would be; the function itself does nothing.
        nint library = NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, Runtime));
        var ensureIsLoaded = (delegate* unmanaged<int>)NativeLibrary.GetExport(library, "WindowsAppRuntime_EnsureIsLoaded");
        _ = ensureIsLoaded();
    }
}
