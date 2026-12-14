using System.Runtime.InteropServices;
using Microsoft.Windows.AppNotifications;
using Windows.Win32;
using Windows.Win32.System.Com;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.PropertiesSystem;

namespace Ag1.Desktop;

/// <summary>
/// What <c>ag1s setup</c> asks of the installed desktop (P8.4 contract 5; plan revision 123, design notes
/// H2), before any window: <c>--setup-shortcut &lt;path&gt;</c> writes the Start-menu shortcut to this executable with the app's
/// AppUserModelID, so the shell groups its windows and toasts under it; <c>--setup-unregister</c> removes what its toasts
/// registered with Windows (<c>AppNotificationManager.UnregisterAll</c>). The CLI is Native AOT and has no COM of its own for this.
/// </summary>
internal static unsafe class SetupFlags
{
    private const string Shortcut = "--setup-shortcut";
    private const string Unregister = "--setup-unregister";

    /// <summary>Whether <paramref name="arguments"/> asked for setup work; if so, <paramref name="exitCode"/> is its result.</summary>
    public static bool TryRun(IReadOnlyList<string> arguments, out int exitCode)
    {
        exitCode = 0;
        if (arguments.Count == 2 && string.Equals(arguments[0], Shortcut, StringComparison.Ordinal))
        {
            exitCode = WriteShortcut(arguments[1]);
            return true;
        }

        if (arguments.Count == 1 && string.Equals(arguments[0], Unregister, StringComparison.Ordinal))
        {
            try
            {
                AppNotificationManager.Default.UnregisterAll();
            }
            catch (COMException)
            {
                // Nothing was registered, or Windows has no notification platform here: there is nothing to remove.
            }

            return true;
        }

        return false;
    }

    private static int WriteShortcut(string path)
    {
        if (Environment.ProcessPath is not { } executable || !Path.IsPathFullyQualified(path) || !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        try
        {
            var link = (IShellLinkW)new ShellLink();
            link.SetPath(executable);
            link.SetWorkingDirectory(Path.GetDirectoryName(executable));
            link.SetIconLocation(executable, 0);
            link.SetDescription("AG1 Sharp");
            var store = (IPropertyStore)link;
            var id = default(PROPVARIANT);
            id.Anonymous.Anonymous.vt = VARENUM.VT_LPWSTR;
            id.Anonymous.Anonymous.Anonymous.pwszVal = (char*)Marshal.StringToCoTaskMemUni(ShellIntegration.AppUserModelId);
            try
            {
                store.SetValue(PInvoke.PKEY_AppUserModel_ID, id);
                store.Commit();
            }
            finally
            {
                _ = PInvoke.PropVariantClear(ref id);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            ((IPersistFile)link).Save(path, fRemember: true);
        }
        catch (COMException)
        {
            return 1;
        }

        TellShell(path);
        return 0;
    }

    /// <summary>
    /// Tells the Windows shell that the shortcut at <paramref name="path"/> changed, then that icons may have (2026-12-04): after
    /// an update that changed the app's icon, Start and search kept showing the old picture, as nothing told the shell. Best effort: the
    /// shortcut is already saved, and nothing here can fail it.
    /// </summary>
    private static void TellShell(string path)
    {
        try
        {
            fixed (char* shortcut = path)
            {
                PInvoke.SHChangeNotify(SHCNE_ID.SHCNE_UPDATEITEM, SHCNF_FLAGS.SHCNF_PATHW, shortcut, null);
            }

            PInvoke.SHChangeNotify(SHCNE_ID.SHCNE_ASSOCCHANGED, SHCNF_FLAGS.SHCNF_IDLIST, null, null);
        }
        catch (Exception failed) when (failed is ExternalException or DllNotFoundException or EntryPointNotFoundException)
        {
            // The shell picks the new icon up later on its own; the shortcut stands.
        }
    }
}
