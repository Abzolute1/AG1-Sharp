using System.Reflection;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The version and commit a build was made from, as people read them: <c>ag1s --version</c> and the desktop's About page. The SDK
/// stamps the commit into the informational version (<c>0.1.0+&lt;40 hex&gt;</c>) when the source is a git checkout; a build from a
/// source archive has no commit, and shows the version alone.
/// </summary>
public static class BuildVersion
{
    /// <summary>How many characters of the commit are shown, as git's short form shows them.</summary>
    public const int ShortCommitLength = 7;

    /// <summary>The version of <paramref name="assembly"/> with its short commit, for example <c>0.1.0, commit 16863e8</c>.</summary>
    public static string Describe(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return Describe(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString(3));
    }

    /// <summary>The version in <paramref name="informationalVersion"/> with its short commit when it names one.</summary>
    public static string Describe(string? informationalVersion)
    {
        string version = Version(informationalVersion);
        return Commit(informationalVersion) is { } commit ? version + ", commit " + commit : version;
    }

    /// <summary>The version alone: what comes before the <c>+</c>, or <c>unknown</c>.</summary>
    public static string Version(string? informationalVersion)
    {
        string version = (informationalVersion ?? string.Empty).Split('+')[0].Trim();
        return version.Length > 0 ? version : "unknown";
    }

    /// <summary>The short commit after the <c>+</c>, when what follows it is a commit id; null otherwise.</summary>
    public static string? Commit(string? informationalVersion)
    {
        int plus = (informationalVersion ?? string.Empty).IndexOf('+', StringComparison.Ordinal);
        if (plus < 0)
        {
            return null;
        }

        string metadata = informationalVersion![(plus + 1)..];
        return metadata.Length >= ShortCommitLength && metadata.All(char.IsAsciiHexDigit) ? metadata[..ShortCommitLength].ToLowerInvariant() : null;
    }
}
