using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Hosting;

/// <summary>Shell launches do not inherit a custom data directory. Keep those windows
/// separate from the installed app and never put their sessions in its jump list.</summary>
public sealed class DesktopIdentity
{
    /// <summary>The installed app's Windows identity, also used by Setup.</summary>
    public const string Installed = "AG1Sharp.Desktop";

    /// <summary>Builds the same instance key as earlier versions for the same Windows profile.</summary>
    public DesktopIdentity(string directory, string localAppData)
    {
        string path = Canonical(directory);
        IsDefault = string.Equals(path, Canonical(Path.Combine(localAppData, HostEnvironment.DefaultDirectoryName)), StringComparison.Ordinal);
        string suffix = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)).AsSpan(0, 8));
        InstanceKey = Installed + "/" + suffix;
        AppId = IsDefault ? Installed : Installed + ".Profile." + suffix;
    }

    /// <summary>Only the installed profile can safely receive activations without an inherited data path.</summary>
    public bool IsDefault { get; }

    /// <summary>WinUI activation key, stable per data directory.</summary>
    public string InstanceKey { get; }

    /// <summary>Windows taskbar grouping, separate for custom data directories.</summary>
    public string AppId { get; }

    private static string Canonical(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
}
