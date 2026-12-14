using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Setup;

/// <summary>
/// The done page's two ways on: the installed desktop, and the user guide in the app Windows opens Markdown with. Each is handed to
/// the shell, as a double-click in Explorer would be, so it runs as the user's own program and outlives setup.
/// </summary>
internal static class AppStarter
{
    /// <summary>The guide's place in an installation.</summary>
    public const string GuideFile = @"Guide\user-guide.md";

    /// <summary>Opens <paramref name="path"/> as Explorer would; false when the shell could not (no file, no app for it).</summary>
    public static unsafe bool Open(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!File.Exists(path))
        {
            return false;
        }

        string folder = Path.GetDirectoryName(path) ?? string.Empty;
        fixed (char* verb = "open")
        fixed (char* file = path)
        fixed (char* directory = folder)
        {
            // ShellExecute answers a value above 32 when it succeeded; the value is no module handle, so nothing is freed.
            HINSTANCE result = PInvoke.ShellExecute(HWND.Null, verb, file, null, directory, SHOW_WINDOW_CMD.SW_SHOWNORMAL);
            return (nint)result.Value > 32;
        }
    }
}
