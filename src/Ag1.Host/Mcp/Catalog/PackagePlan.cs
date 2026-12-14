using System.Text.RegularExpressions;

namespace Ag1.Host.Mcp.Catalog;
/// <summary>
/// What installing a package takes (the owner's request of 2026-12-03): its kind, its exact version, and for an image its full
/// reference; or why it is not installed: a kind AG1 Sharp does not install, a server that is not a program on stdin and stdout, a
/// version that is not exact (such as <c>latest</c>), so that what is installed could not be pinned, or a name that could not be passed
/// to the installer as it is.
/// </summary>
/// <param name="Kind">Its kind; <see cref="PackageKind.None"/> when refused.</param>
/// <param name="Version">Its exact version; null for an image, whose version is in <paramref name="Image"/>.</param>
/// <param name="Image">An image's full reference with its tag or digest; null for any other kind.</param>
/// <param name="Refusal">Why it is not installed, in plain words; null when it is.</param>
internal sealed partial record PackagePlan(PackageKind Kind, string? Version, string? Image, string? Refusal)
{
    /// <summary>The plan of <paramref name="package"/>.</summary>
    public static PackagePlan Of(CatalogPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (!string.Equals(package.Transport, "stdio", StringComparison.OrdinalIgnoreCase))
        {
            return Refused("This package runs its own web server, which AG1 Sharp does not start. Choose another way if it has one.");
        }

        switch (package.RegistryType)
        {
            case "npm":
                return !NpmName().IsMatch(package.Identifier) ? Unsafe()
                    : IsExact(package.Version) ? new PackagePlan(PackageKind.Npm, package.Version, null, null)
                    : NotPinned(package.Version);
            case "pypi":
                return !PythonName().IsMatch(package.Identifier) ? Unsafe()
                    : IsExact(package.Version) ? new PackagePlan(PackageKind.Python, package.Version, null, null)
                    : NotPinned(package.Version);
            case "oci":
                return ImagePlan(package);
            case "mcpb":
                return Refused("An MCP bundle cannot be added yet. Choose another way if it has one.");
            case "nuget":
                return Refused("A .NET tool package cannot be added yet. Choose another way if it has one.");
            default:
                return Refused($"AG1 Sharp cannot install a {package.RegistryType} package yet. Choose another way if it has one.");
        }
    }

    /// <summary>A version that names one release: digits first, then letters, digits, <c>.</c>, <c>-</c>, <c>+</c> or <c>_</c>; never a range or <c>latest</c>.</summary>
    public static bool IsExact(string? version) => version is not null && ExactVersion().IsMatch(version);

    private static PackagePlan ImagePlan(CatalogPackage package)
    {
        string reference = package.Identifier;
        int slash = reference.LastIndexOf('/');
        bool digest = reference.Contains("@sha256:", StringComparison.Ordinal);
        bool tagged = reference.IndexOf(':', slash + 1) >= 0;
        if (!digest && !tagged)
        {
            if (!IsExact(package.Version))
            {
                return NotPinned(package.Version);
            }

            reference += ":" + package.Version;
        }

        string tag = digest ? "sha256" : reference[(reference.LastIndexOf(':') + 1)..];
        return !ImageName().IsMatch(reference) ? Unsafe()
            : string.Equals(tag, "latest", StringComparison.OrdinalIgnoreCase) || (!digest && !IsExact(tag)) ? NotPinned(tag)
            : new PackagePlan(PackageKind.Docker, null, reference, null);
    }

    private static PackagePlan Refused(string why) => new(PackageKind.None, null, null, why);

    private static PackagePlan NotPinned(string? version) =>
        Refused($"The registry does not name one exact version of this package (it says '{version ?? "nothing"}'), so what would be installed could not be pinned. Choose another way if it has one.");

    private static PackagePlan Unsafe() => Refused("This package's name holds characters AG1 Sharp will not pass to an installer.");

    [GeneratedRegex(@"\A[0-9][0-9A-Za-z.+_-]{0,63}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ExactVersion();

    [GeneratedRegex(@"\A(@[a-z0-9~-][a-z0-9._~-]{0,100}/)?[a-z0-9~-][a-z0-9._~-]{0,100}\z", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NpmName();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,100}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PythonName();

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9._/-]{0,200}(:[A-Za-z0-9._-]{1,128})?(@sha256:[a-f0-9]{64})?\z", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ImageName();
}
