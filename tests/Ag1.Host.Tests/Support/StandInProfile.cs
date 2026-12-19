using System.Diagnostics;
using Ag1.Contracts.Ipc;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.Support;

/// <summary>
/// A stand-in for the user's local application data, in a folder of the test's own: the tests of the AG1-dev switches never
/// touch the user's real <c>%LOCALAPPDATA%\AG1Sharp</c>. Its folder has a name longer than 8.3, so that a volume that keeps
/// short names gives it one. Disposing it deletes the folder; a junction in it is removed, not followed.
/// </summary>
internal sealed class StandInProfile : IDisposable
{
    private StandInProfile(string root, bool createDefault)
    {
        Root = root;
        LocalApplicationData = Directory.CreateDirectory(Path.Combine(root, "LocalData")).FullName;
        DefaultDirectory = HostEnvironment.DefaultDirectory(LocalApplicationData);
        if (createDefault)
        {
            _ = Directory.CreateDirectory(DefaultDirectory);
        }
    }

    /// <summary>The folder that holds everything the stand-in makes.</summary>
    public string Root { get; }

    /// <summary>The stand-in for the user's local application data.</summary>
    public string LocalApplicationData { get; }

    /// <summary>The stand-in for the user's own default data directory.</summary>
    public string DefaultDirectory { get; }

    /// <summary>A stand-in whose default data directory exists or, with <paramref name="createDefault"/> false, does not yet.</summary>
    public static StandInProfile Create(bool createDefault = true) =>
        // Keep both names longer than 8.3, with room for the Host's scratch paths under the hosted account's TEMP.
        new(TestManifest.CreateFolder("ag1s-p-"), createDefault);

    /// <summary>Creates a directory beside the default one, which is not it.</summary>
    public string Elsewhere(string name = "elsewhere") => Directory.CreateDirectory(Path.Combine(LocalApplicationData, name)).FullName;

    /// <summary>Creates a directory junction named <paramref name="name"/> in <see cref="Root"/> to <paramref name="target"/>, as <c>mklink /J</c> does.</summary>
    public string Junction(string name, string target)
    {
        string link = Path.Combine(Root, name);
        var start = new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using Process process = Process.Start(start)!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"mklink /J failed: {process.StandardError.ReadToEnd()}");
        return link;
    }

    /// <summary>
    /// Removes the junctions first, each itself: the framework's recursive delete takes a junction for a volume mount point and fails
    /// without elevation (as <c>TestWorkspace</c> found).
    /// </summary>
    public void Dispose()
    {
        foreach (string child in Directory.GetDirectories(Root).Where(static child => File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint)))
        {
            Directory.Delete(child);
        }

        TestManifest.DeleteFolder(Root);
    }
}
