using System.Diagnostics;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Security.Windows.Paths;
using Ag1.Testing;
using Ag1.Testing.Manifest;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>
/// A workspace root in its own temporary directory, with a sibling directory that stands for "outside". It is not
/// granted to any container: these tests run as the user and exercise the path rules, not the access control.
/// </summary>
internal sealed class TestWorkspace : IDisposable
{
    private readonly string _container;

    public TestWorkspace()
    {
        _container = TestManifest.CreateFolder("ag1s-paths-");
        Root = Directory.CreateDirectory(Path.Combine(_container, "root")).FullName;
        Outside = Directory.CreateDirectory(Path.Combine(_container, "outside")).FullName;
        Grant = GrantFor(Root);
    }

    /// <summary>The workspace root.</summary>
    public string Root { get; }

    /// <summary>A directory beside the root that no workspace path may ever reach.</summary>
    public string Outside { get; }

    /// <summary>A grant record carrying the root's real identity.</summary>
    public WorkspaceGrant Grant { get; private set; }

    public WorkspaceHandle Open() => WorkspaceHandle.Open(Grant, new SeededRandomSource(20261115));

    /// <summary>Writes a file below the root through the ordinary file API, creating its directory.</summary>
    public string Write(string relativePath, string content)
    {
        string path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Creates a junction below the root that points at <paramref name="target"/>. Junctions need no privilege.</summary>
    public string Junction(string relativePath, string target)
    {
        string link = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        CreateJunction(link, target);
        return link;
    }

    /// <summary>The names of everything directly inside a directory, sorted.</summary>
    public static string[] NamesIn(string directory) =>
        [.. Directory.EnumerateFileSystemEntries(directory).Select(static entry => Path.GetFileName(entry)!).Order(StringComparer.Ordinal)];

    public static void CreateJunction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target])
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(start)!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"mklink /J failed: {process.StandardError.ReadToEnd()}");
    }

    public static WorkspaceGrant GrantFor(string root)
    {
        using SafeFileHandle handle = NtFile.OpenDirectoryByPath(root);
        (ulong volume, UInt128 fileId) = NtFile.Identity(handle);
        var workspace = new WorkspaceId(0x7e57_0010);
        return new WorkspaceGrant(workspace, root, volume, fileId, "S-1-15-3-1024-1", "S-1-15-3-1024-2", CapabilityNames.Profile(workspace), "D:");
    }

    public void Dispose()
    {
        RemoveLinks(_container);
        TestManifest.DeleteFolder(_container);
    }

    /// <summary>
    /// Removes every junction below a directory, wherever a test moved it. The framework's recursive delete treats
    /// a junction as a volume mount point and fails without elevation; deleting the junction itself needs none.
    /// </summary>
    private static void RemoveLinks(string directory)
    {
        foreach (string child in Directory.GetDirectories(directory))
        {
            if (File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint))
            {
                Directory.Delete(child);
            }
            else
            {
                RemoveLinks(child);
            }
        }
    }
}
