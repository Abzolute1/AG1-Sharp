using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Ag1.Gate.Steps;

/// <summary>
/// §11's EX-D2 snapshot (plan revision 130, design notes H9), as one sorted map: the isolated profile's
/// files and folders under <c>Local</c> and <c>Roaming</c>, every value under its registry key, the user's own <c>PATH</c> and
/// uninstall entry (which the profile must never change), the <c>AG1Sharp/*</c> credentials by name, the registered
/// <c>ag1s.*</c> AppContainer profiles, and the workspace root's SDDL. Two snapshots are compared entry by entry.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class InstallSnapshot
{
    /// <summary>The prefix of every credential the product keeps.</summary>
    public const string CredentialPrefix = "AG1Sharp/";

    private static readonly string[] Roots = ["Local", "Roaming"];

    /// <summary>Takes the snapshot; <paramref name="credentials"/> and <paramref name="profiles"/> are read by the caller's tools.</summary>
    public static SortedDictionary<string, string> Take(string profile, string registryKey, string workspace, IEnumerable<string> credentials, IEnumerable<string> profiles)
    {
        var snapshot = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string root in Roots.Select(name => Path.Combine(profile, name)).Where(Directory.Exists))
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetRelativePath(profile, entry);
                snapshot[(File.Exists(entry) ? "file " : "folder ") + name] = File.Exists(entry) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(entry))) : string.Empty;
            }
        }

        using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(registryKey))
        {
            if (key is not null)
            {
                Values(key, string.Empty, snapshot);
            }
        }

        using (RegistryKey? environment = Registry.CurrentUser.OpenSubKey("Environment"))
        {
            snapshot["user's own PATH"] = environment?.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "(none)";
        }

        using (RegistryKey? entry = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\AG1Sharp"))
        {
            snapshot["user's own uninstall entry"] = entry is null ? "absent" : "present";
        }

        foreach (string credential in credentials)
        {
            snapshot["credential " + credential] = string.Empty;
        }

        foreach (string name in profiles)
        {
            snapshot["AppContainer profile " + name] = string.Empty;
        }

        snapshot["workspace SDDL"] = new DirectoryInfo(workspace).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)
            .GetSecurityDescriptorSddlForm(AccessControlSections.Access | AccessControlSections.Owner);
        return snapshot;
    }

    /// <summary>Every entry that differs, as one line each: added, removed or changed.</summary>
    public static IReadOnlyList<string> Differences(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var lines = new List<string>();
        foreach (string key in before.Keys.Union(after.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            bool had = before.TryGetValue(key, out string? was);
            bool has = after.TryGetValue(key, out string? now);
            if (had && !has)
            {
                lines.Add("removed: " + key);
            }
            else if (!had && has)
            {
                lines.Add("added: " + key);
            }
            else if (!string.Equals(was, now, StringComparison.Ordinal))
            {
                lines.Add($"changed: {key}");
            }
        }

        return lines;
    }

    /// <summary>The <c>AG1Sharp/*</c> targets <c>cmdkey /list</c> printed, names only.</summary>
    public static IReadOnlyList<string> Credentials(string cmdkeyList)
    {
        ArgumentNullException.ThrowIfNull(cmdkeyList);
        return [.. cmdkeyList.Split('\n')
            .Select(static line => line.Trim())
            .Where(static line => line.StartsWith("Target:", StringComparison.Ordinal))
            .Select(static line => line[(line.IndexOf("target=", StringComparison.Ordinal) is int at and >= 0 ? at + 7 : 7)..].Trim())
            .Where(static target => target.StartsWith(CredentialPrefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>The profiles <c>ag1s-probe cleanup --check</c> found.</summary>
    public static IReadOnlyList<string> Profiles(string cleanupCheck)
    {
        ArgumentNullException.ThrowIfNull(cleanupCheck);
        return [.. cleanupCheck.Split('\n').Select(static line => line.Trim()).Where(static line => line.StartsWith("found profile ", StringComparison.Ordinal)).Select(static line => line["found profile ".Length..]).Order(StringComparer.Ordinal)];
    }

    private static void Values(RegistryKey key, string path, SortedDictionary<string, string> snapshot)
    {
        snapshot["registry key " + path] = string.Empty;
        foreach (string name in key.GetValueNames())
        {
            object? value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            snapshot[$"registry value {path}\\{name}"] = key.GetValueKind(name) + ":" + (value is string[] many ? string.Join('|', many) : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
        }

        foreach (string child in key.GetSubKeyNames())
        {
            using RegistryKey? sub = key.OpenSubKey(child);
            if (sub is not null)
            {
                Values(sub, path + "\\" + child, snapshot);
            }
        }
    }
}
