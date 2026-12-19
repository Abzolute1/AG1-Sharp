using Ag1.Contracts.Ipc;
using Ag1.Testing.Manifest;
using Windows.Win32;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// The built app, hard-linked file by file into a folder of the test's own, with <c>ag1s-host.exe</c> beside it a hard link to this
/// test process's image (audit 2026-12-02, P2). The app talks only to the Host beside it, by file identity; the UI tests' Host runs
/// in this process, so the Host beside the app is this process's image: the app's own rule, with nothing in it that ships. Used only
/// while a Host of this process serves the app's data directory, so the app never finds the pipe free and starts that "Host".
/// </summary>
internal static class LinkedInstall
{
    /// <summary>Links the app built at <paramref name="builtExecutable"/> into a new folder; returns the folder and the app in it.</summary>
    public static (string Folder, string Executable) Create(string builtExecutable)
    {
        string built = Path.GetDirectoryName(builtExecutable)!;
        string folder = TestManifest.CreateLinkedInstallFolder();
        try
        {
            foreach (string directory in Directory.EnumerateDirectories(built, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(Path.Combine(folder, Path.GetRelativePath(built, directory)));
            }

            foreach (string file in Directory.EnumerateFiles(built, "*", SearchOption.AllDirectories))
            {
                Link(Path.Combine(folder, Path.GetRelativePath(built, file)), file);
            }

            Link(Path.Combine(folder, HostEnvironment.HostExecutable), Environment.ProcessPath!);
            return (folder, Path.Combine(folder, Path.GetFileName(builtExecutable)));
        }
        catch
        {
            TestManifest.DeleteFolder(folder);
            throw;
        }
    }

    private static void Link(string link, string target)
    {
        if (!UiNative.CreateHardLink(link, target))
        {
            throw new IOException($"{link} could not be linked to {target} (Windows error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}); the app and the test must be on one volume.");
        }
    }
}
