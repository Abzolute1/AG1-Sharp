using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace Ag1.Desktop;

/// <summary>
/// One running app per data directory (P6.4 contract 7; plan revision 94, design notes C38), through the
/// Windows App SDK's <c>AppInstance</c>. The first to start registers under a key named by its data directory; a second
/// hands its launch to the first and ends, and the first does what it was asked. A test's app, whose data directory is its
/// own, never meets the owner's.
/// </summary>
internal static class SingleInstance
{
    /// <summary>The instance this process registered as the first; null in one that handed its launch on.</summary>
    public static AppInstance? Registered { get; private set; }

    /// <summary>The data directory this process serves: <c>AG1S_DATA_DIR</c>, else the user's default.</summary>
    public static string DataDirectory()
    {
        string? variable = Environment.GetEnvironmentVariable(HostEnvironment.DataDirectoryVariable);
        return string.IsNullOrWhiteSpace(variable)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), HostEnvironment.DefaultDirectoryName)
            : Path.GetFullPath(variable);
    }

    /// <summary>Registers this process as the first, or finds the first already registered; null when this one is the first.</summary>
    public static AppInstance? First()
    {
        string install = DataDirectory().TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
        string key = ShellIntegration.AppUserModelId + "/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(install)).AsSpan(0, 8));
        AppInstance chosen = AppInstance.FindOrRegisterForKey(key);
        if (chosen.IsCurrent)
        {
            Registered = chosen;
            return null;
        }

        return chosen;
    }

    /// <summary>Hands this process's launch to <paramref name="first"/>, which may then bring its window to the front.</summary>
    public static async Task HandOnAsync(AppInstance first)
    {
        ArgumentNullException.ThrowIfNull(first);
        Windows.Win32.PInvoke.AllowSetForegroundWindow(first.ProcessId);
        await first.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
    }

    /// <summary>The words of a launch handed on: its command line split at spaces; none for another kind of activation.</summary>
    public static IReadOnlyList<string> ArgumentsOf(AppActivationArguments activation)
    {
        ArgumentNullException.ThrowIfNull(activation);
        return activation.Kind == ExtendedActivationKind.Launch && activation.Data is ILaunchActivatedEventArgs launched
            ? launched.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
    }
}
