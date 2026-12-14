using System.Globalization;
using System.Text.Json;
using Ag1.Probe.Run;
using Ag1.Security.Windows;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace Ag1.Probe;

/// <summary>
/// The manifests test runs keep of what they grant and create (design spec P2.9, revisions 13 and 14, Y6): one
/// JSON-lines file per test process under <c>%TEMP%\ag1s-test-manifest\</c>, named
/// <c>&lt;pid&gt;-&lt;process start time as 16 hex digits&gt;.jsonl</c>. A run that ends cleanly deletes its file. A file
/// whose process is gone is what a killed run left; what it lists and never revoked is still on the machine.
/// </summary>
internal static class TestManifests
{
    /// <summary>Where the manifests are kept.</summary>
    public static string Directory => Path.Combine(Path.GetTempPath(), "ag1s-test-manifest");

    /// <summary>The manifests whose process is gone, each with what it granted or created and never revoked.</summary>
    public static IReadOnlyList<(string File, IReadOnlyList<ManifestEntry> Left)> OfEndedRuns()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return [];
        }

        var ended = new List<(string, IReadOnlyList<ManifestEntry>)>();
        foreach (string file in System.IO.Directory.EnumerateFiles(Directory, "*.jsonl").Order(StringComparer.Ordinal))
        {
            if (IsRunning(Path.GetFileNameWithoutExtension(file)))
            {
                continue;
            }

            try
            {
                ended.Add((file, Outstanding(file)));
            }
            catch (Exception gone) when (gone is FileNotFoundException or DirectoryNotFoundException)
            {
                // Removed since it was listed: by its own run as it ended, or by another cleanup; nothing of it is left to us.
            }
        }

        return ended;
    }

    /// <summary>Removes what a manifest lists and never revoked, then the manifest itself.</summary>
    public static void Apply(string file, IReadOnlyList<ManifestEntry> left)
    {
        foreach (ManifestEntry entry in left)
        {
            if (string.Equals(entry.Kind, ManifestEntry.Access, StringComparison.Ordinal) && System.IO.Directory.Exists(entry.Path))
            {
                ContainmentMaintenance.RemoveAccessEntries(entry.Path, entry.Sids ?? []);
            }
            else if (string.Equals(entry.Kind, ManifestEntry.Folder, StringComparison.Ordinal) && System.IO.Directory.Exists(entry.Path))
            {
                PrepareForDelete(entry.Path);
                System.IO.Directory.Delete(entry.Path, recursive: true);
            }
            else if (string.Equals(entry.Kind, ManifestEntry.Profile, StringComparison.Ordinal))
            {
                ContainmentMaintenance.DeleteProfiles([entry.Path]);
            }
        }

        File.Delete(file);
    }

    /// <summary>
    /// Readies a folder for the framework's recursive delete. Every junction or link below it is removed first: the
    /// delete treats a junction as a mount point and fails without elevation, while deleting the link itself needs none
    /// and leaves its target alone. Every read-only file is made writable, since the delete stops at the first one
    /// (git keeps its objects read-only; plan revision 50).
    /// </summary>
    private static void PrepareForDelete(string directory)
    {
        foreach (string file in System.IO.Directory.GetFiles(directory))
        {
            FileAttributes attributes = File.GetAttributes(file);
            if (attributes.HasFlag(FileAttributes.ReadOnly))
            {
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
            }
        }

        foreach (string child in System.IO.Directory.GetDirectories(directory))
        {
            if (File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint))
            {
                System.IO.Directory.Delete(child);
            }
            else
            {
                PrepareForDelete(child);
            }
        }
    }

    /// <summary>
    /// The grants of a manifest with no revoke after them; a folder counts only while it still exists, and a profile only
    /// while it is registered.
    /// </summary>
    private static List<ManifestEntry> Outstanding(string file)
    {
        var open = new List<ManifestEntry>();
        foreach (string line in File.ReadLines(file).Where(static line => line.Length > 0))
        {
            ManifestEntry? entry;
            try
            {
                entry = JsonSerializer.Deserialize(line, ProbeJsonContext.Default.ManifestEntry);
            }
            catch (JsonException)
            {
                // A line cut short by the kill; whatever it meant was never acted on.
                continue;
            }

            if (entry is null)
            {
                continue;
            }

            if (string.Equals(entry.Op, ManifestEntry.Grant, StringComparison.Ordinal))
            {
                open.Add(entry);
            }
            else
            {
                open.RemoveAll(granted => granted.Revokes(entry));
            }
        }

        IReadOnlyList<string> registered = ContainmentMaintenance.RegisteredProfiles();
        return
        [
            .. open.Where(entry => entry.Kind switch
            {
                ManifestEntry.Folder => System.IO.Directory.Exists(entry.Path),
                ManifestEntry.Profile => registered.Contains(entry.Path, StringComparer.OrdinalIgnoreCase),
                _ => true,
            }),
        ];
    }

    /// <summary>
    /// Whether the process the name gives is still the one running under that id. A process that has exited is not
    /// running, even while some handle still keeps its object (and so its id and start time) alive: a killed test run
    /// is ended as soon as it has exited, whoever still holds it.
    /// </summary>
    private static bool IsRunning(string name)
    {
        string[] parts = name.Split('-');
        if (parts.Length != 2 || !uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out uint pid))
        {
            return false;
        }

        using SafeFileHandle process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_ACCESS_RIGHTS.PROCESS_SYNCHRONIZE, false, pid);
        if (process.IsInvalid || !PInvoke.GetProcessTimes(process, out FILETIME created, out _, out _, out _))
        {
            return false;
        }

        ulong start = ((ulong)(uint)created.dwHighDateTime << 32) | (uint)created.dwLowDateTime;
        return string.Equals(start.ToString("x16", CultureInfo.InvariantCulture), parts[1], StringComparison.OrdinalIgnoreCase)
            && PInvoke.WaitForSingleObject(process, 0) == WAIT_EVENT.WAIT_TIMEOUT;
    }
}
