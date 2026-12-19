using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Ag1.Testing.Manifest;

/// <summary>
/// The manifest of what this test process grants and creates (design spec P2.9, revisions 13 and 14, Y6): one
/// JSON-lines file under <c>%TEMP%\ag1s-test-manifest\</c>, named <c>&lt;pid&gt;-&lt;process start time as 16 hex
/// digits&gt;.jsonl</c>. Every entry is written and flushed to disk before its grant, and its revoke after; when the
/// process ends with everything revoked and removed, the file goes. If the process is killed, the file stays and
/// <c>ag1s-probe cleanup</c> removes what it lists.
/// </summary>
public static class TestManifest
{
    private const string Grant = "grant";
    private const string Revoke = "revoke";
    private const string Access = "access";
    private const string Folder = "folder";
    private const string Profile = "profile";

    private static readonly Lock Gate = new();
    private static readonly List<(string Kind, string Path, string Sids)> Outstanding = [];
    private static FileStream? _file;

    /// <summary>Creates a temporary folder of the test's own and registers it.</summary>
    public static string CreateFolder(string prefix)
    {
        string path = Directory.CreateTempSubdirectory(prefix).FullName;
        Write(Grant, Folder, path, sids: null, sddl: null);
        return path;
    }

    /// <summary>Hard links must live on the test executable's volume even when TEMP is on a different drive.</summary>
    public static string CreateLinkedInstallFolder()
    {
        if (string.Equals(Path.GetPathRoot(AppContext.BaseDirectory), Path.GetPathRoot(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
        {
            return CreateFolder("ag1s-app-");
        }

        string path = Path.Combine(AppContext.BaseDirectory, "ag1s-app-" + Path.GetRandomFileName());
        if (Path.Exists(path))
        {
            throw new IOException("The linked install requires a new test directory.");
        }

        Directory.CreateDirectory(path);
        Write(Grant, Folder, path, sids: null, sddl: null);
        return path;
    }

    /// <summary>
    /// Deletes a folder <see cref="CreateFolder"/> made, and records that it is gone once it is. A read-only file in it,
    /// as git keeps its objects, is made writable first, since the recursive delete stops at the first one; a link is
    /// not followed (plan revision 50).
    /// </summary>
    public static void DeleteFolder(string path)
    {
        MakeWritable(path);
        Directory.Delete(path, recursive: true);
        Write(Revoke, Folder, path, sids: null, sddl: null);
    }

    private static void MakeWritable(string directory)
    {
        foreach (string file in Directory.GetFiles(directory))
        {
            FileAttributes attributes = File.GetAttributes(file);
            if (attributes.HasFlag(FileAttributes.ReadOnly))
            {
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
            }
        }

        foreach (string child in Directory.GetDirectories(directory).Where(static child => !File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint)))
        {
            MakeWritable(child);
        }
    }

    /// <summary>Registers an access entry for <paramref name="sids"/> before it is added to <paramref name="path"/>.</summary>
    public static void Granting(string path, IReadOnlyList<string> sids, string sddlBefore) => Write(Grant, Access, path, sids, sddlBefore);

    /// <summary>Records that the access entry for <paramref name="sids"/> was removed from <paramref name="path"/>.</summary>
    public static void Revoked(string path, IReadOnlyList<string> sids) => Write(Revoke, Access, path, sids, sddl: null);

    /// <summary>
    /// Registers AppContainer profiles by name before they may be created. <c>ag1s-probe cleanup</c> deletes only profiles a
    /// manifest names this way, never the user's own (audit 2026-12-02, C8).
    /// </summary>
    public static void CreatingProfiles(IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            Write(Grant, Profile, name, sids: null, sddl: null);
        }
    }

    /// <summary>Records that the profiles <see cref="CreatingProfiles"/> registered are deleted.</summary>
    public static void DeletedProfiles(IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            Write(Revoke, Profile, name, sids: null, sddl: null);
        }
    }

    private static void Write(string op, string kind, string path, IReadOnlyList<string>? sids, string? sddl)
    {
        using var line = new MemoryStream();
        using (var json = new Utf8JsonWriter(line))
        {
            json.WriteStartObject();
            json.WriteString("op", op);
            json.WriteString("kind", kind);
            json.WriteString("path", path);
            if (sids is not null)
            {
                json.WriteStartArray("sids");
                foreach (string sid in sids)
                {
                    json.WriteStringValue(sid);
                }

                json.WriteEndArray();
            }

            if (sddl is not null)
            {
                json.WriteString("sddl", sddl);
            }

            json.WriteEndObject();
        }

        line.WriteByte((byte)'\n');
        string key = string.Join(',', (sids ?? []).Order(StringComparer.OrdinalIgnoreCase));
        lock (Gate)
        {
            _file ??= Open();
            _file.Write(line.GetBuffer(), 0, (int)line.Length);
            _file.Flush(flushToDisk: true);
            if (string.Equals(op, Grant, StringComparison.Ordinal))
            {
                Outstanding.Add((kind, path, key));
            }
            else
            {
                Outstanding.RemoveAll(entry => string.Equals(entry.Kind, kind, StringComparison.Ordinal) && string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase) && string.Equals(entry.Sids, key, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    private static FileStream Open()
    {
        string directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ag1s-test-manifest")).FullName;
        using Process self = Process.GetCurrentProcess();
        string name = string.Create(CultureInfo.InvariantCulture, $"{Environment.ProcessId}-{self.StartTime.ToFileTimeUtc():x16}.jsonl");
        var file = new FileStream(Path.Combine(directory, name), FileMode.CreateNew, FileAccess.Write, FileShare.Read | FileShare.Delete);
        AppDomain.CurrentDomain.ProcessExit += static (_, _) => Close();
        return file;
    }

    /// <summary>At the end of the process: the file goes only when nothing it lists is still on the machine.</summary>
    private static void Close()
    {
        lock (Gate)
        {
            if (_file is null)
            {
                return;
            }

            string path = _file.Name;
            _file.Dispose();
            _file = null;
            if (Outstanding.TrueForAll(static entry => string.Equals(entry.Kind, Folder, StringComparison.Ordinal) && !Directory.Exists(entry.Path)))
            {
                File.Delete(path);
            }
        }
    }
}
